// Convert local artwork to the small, static mesh format used by both Players.
const fs = require('node:fs');
const path = require('node:path');
const { createHash, randomUUID } = require('node:crypto');

const root = path.resolve(__dirname, '..');
const cache = path.join(root, '.agent_cache', 'assimpjs-0.0.10');
const formats = new Set(['.glb', '.gltf', '.fbx', '.obj', '.dae', '.stl', '.ply', '.3ds']);
const sidecars = new Set(['.mtl', '.bin', '.jpg', '.jpeg', '.png']);
const MiB = 1024 * 1024;

// Import budget (raised 2026-12-14 to admit 4096-square three-map exports).
// Keep in step with StaticModel.MaximumBytes / MaximumPixels / MaximumTextureEdge.
const MAX_SOURCE_BYTES = 96 * MiB;
const MAX_SIDECAR_BYTES = 192 * MiB;
const MAX_PACKET_BYTES = 96 * MiB;
const MAX_TEXTURE_EDGE = 4096;
const MAX_PACKET_PIXELS = 50331648;
const HIGH_TEXTURE_PIXELS = 12582912; // decoded RGBA above ~48 MiB per model warrants a device check
const MAX_VERTICES = 90000;
const MAX_TRIANGLES = 30000;
const MAX_MATERIALS = 8;
const hash = bytes => createHash('sha256').update(bytes).digest('hex');

function ensureLocalDirectory(folder) {
    const relative = path.relative(root, folder);
    if (!relative || relative === '..' || relative.startsWith('..' + path.sep) || path.isAbsolute(relative))
        throw Error(`输出目录须在 ${root} 下`);
    let current = root;
    for (const name of relative.split(path.sep)) {
        current = path.join(current, name);
        if (!fs.existsSync(current)) fs.mkdirSync(current, { recursive: true });
        const entry = fs.lstatSync(current);
        if (!entry.isDirectory() || entry.isSymbolicLink()) throw Error(`无法使用链接或非文件夹路径 ${current}`);
    }
}

async function loadAssimp() {
    // Pin the npm distribution, including both license notices. No global npm install.
    const files = {
        'license.assimp.txt': 'da978696800e69195b770670edcc4597c002205723c5ae999b8541acb2c83cd1',
        'license.assimpjs.txt': '5ffac3a19157f9ef35fd492f723f12310ef8aa49eb579cffb510e808574fa19c',
        'assimpjs.js': 'b9a7702a2156c2b060fb2ba1cf67a25bd2105b7f63774ff9e66ad91ce3e98ff1',
        'assimpjs.wasm': '4dec0cd7963531ff8df7f3e99665473454ad47e612a643c3c58f9602d2f08a41'
    };
    ensureLocalDirectory(cache);
    for (const [file, digest] of Object.entries(files)) {
        const local = path.join(cache, file);
        if (fs.existsSync(local) && fs.lstatSync(local).isFile() && hash(fs.readFileSync(local)) === digest) continue;
        const response = await fetch(`https://cdn.jsdelivr.net/npm/assimpjs@0.0.10/dist/${file}`,
            { signal: AbortSignal.timeout(45000) });
        if (!response.ok) throw Error(`下载 ${file} 失败，HTTP ${response.status}`);
        const bytes = Buffer.from(await response.arrayBuffer());
        if (hash(bytes) !== digest) throw Error(`${file} 校验失败`);
        writeAtomic(local, bytes);
    }
    return require(path.join(cache, 'assimpjs.js'))();
}

function writeAtomic(file, data) {
    const temp = file + '.' + randomUUID() + '.part';
    try {
        fs.writeFileSync(temp, data, { flag: 'wx' });
        fs.renameSync(temp, file);
    } finally {
        if (fs.existsSync(temp)) fs.unlinkSync(temp);
    }
}

function extension(file) { return path.extname(file).toLowerCase(); }

function collect(dir, types, prefix = '') {
    const found = [];
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        if (entry.isSymbolicLink() || entry.name.startsWith('.')) continue;
        const name = prefix + entry.name;
        if (entry.isDirectory()) found.push(...collect(path.join(dir, entry.name), types, name + '/'));
        else if (entry.isFile() && types.has(extension(name))) found.push(name);
    }
    return found.sort();
}

function parseSource(assimp, file) {
    const directory = path.dirname(file);
    const input = new assimp.FileList();
    const images = new Map();
    let output;
    try {
        if (!formats.has(extension(file)) || !fs.statSync(file).isFile()) throw Error('请指定支持的模型文件');
        if (fs.statSync(file).size > MAX_SOURCE_BYTES) throw Error('源模型超过 96 MiB');
        const main = fs.readFileSync(file);
        const binary = extension(file) === '.glb';
        if (binary || extension(file) === '.gltf') {
            if (binary && (main.length < 20 || main.toString('ascii', 0, 4) !== 'glTF' || main.readUInt32LE(4) !== 2 ||
                main.readUInt32LE(8) !== main.length || main.toString('ascii', 16, 20) !== 'JSON' || main.readUInt32LE(12) > main.length - 20))
                throw Error('GLB 头或长度无效，需要 glTF 2.0');
            const gltf = JSON.parse((binary ? main.subarray(20, 20 + main.readUInt32LE(12)) : main).toString('utf8'));
            if (gltf.asset?.version !== '2.0' || gltf.animations?.length || gltf.skins?.length ||
                gltf.meshes?.some(m => m.primitives.some(p => p.targets?.length)) || gltf.extensionsRequired?.length)
                throw Error('请导出不带动画、蒙皮、形变目标及必需扩展的静态 glTF 2.0');
            for (const item of [...(gltf.buffers || []), ...(gltf.images || [])]) {
                if (item.uri && !item.uri.startsWith('data:') && (binary || /^(?:\w+:|[\\/])|(?:^|[\\/])\.\.(?:[\\/]|$)/.test(item.uri)))
                    throw Error('GLB 请内嵌全部数据，glTF 请使用模型目录内的相对路径');
            }
        }
        input.AddFile(path.basename(file), main);
        let total = main.length;
        if (!binary) {
            for (const name of collect(directory, sidecars)) {
                const full = path.join(directory, name);
                total += fs.statSync(full).size;
                if (total > MAX_SIDECAR_BYTES) throw Error('配套文件总量超过 192 MiB，请为该模型单独建文件夹');
                const bytes = fs.readFileSync(full);
                input.AddFile(name, bytes);
                images.set(name.toLowerCase(), bytes);
            }
        }
        output = assimp.ConvertFileList(input, 'assjson');
        if (!output.IsSuccess() || !output.FileCount()) throw Error(`Assimp 无法解析，错误码 ${output.GetErrorCode()}`);
        const scene = JSON.parse(Buffer.from(output.GetFile(0).GetContent()).toString('utf8'));
        if (scene.animations?.length || scene.meshes?.some(mesh => mesh.bones?.length || mesh.animmeshes?.length))
            throw Error('请先将动画或蒙皮烘焙成静态模型');
        return { scene, images };
    } finally {
        output?.delete();
        input.delete();
    }
}

function imagePixels(image) {
    if (image.length >= 33 && image.subarray(0, 8).toString('hex') === '89504e470d0a1a0a' && image.toString('ascii', 12, 16) === 'IHDR')
        return [image.readUInt32BE(16), image.readUInt32BE(20)];
    if (image[0] === 255 && image[1] === 216) {
        let pos = 2;
        while (pos + 9 < image.length && image[pos++] === 255) {
            while (image[pos] === 255) pos++;
            const marker = image[pos++];
            const size = image.readUInt16BE(pos);
            if (size < 2 || pos + size > image.length) break;
            if ([192, 193, 194].includes(marker)) return [image.readUInt16BE(pos + 5), image.readUInt16BE(pos + 3)];
            pos += size;
        }
    }
    throw Error('基础色贴图需为有效 PNG 或 JPEG');
}

function readMaterial(scene, index, images, warnings) {
    const props = scene.materials?.[index]?.properties || [];
    const find = key => props.find(p => p.key === key)?.value;
    const color = find('$clr.base') ?? find('$clr.diffuse') ?? [1, 1, 1];
    const maps = props.filter(p => p.key === '$tex.file');
    const tex = maps.find(p => p.semantic === 12) ?? maps.find(p => p.semantic === 1);
    if (maps.some(p => ![1, 12].includes(p.semantic))) warnings.add('仅保留基础色贴图，忽略法线、金属等附加通道');
    if (color[3] < 1 || find('$mat.opacity') < 1 || ['BLEND', 'MASK'].includes(find('$mat.gltf.alphaMode')))
        throw Error('透明或镂空材质需先改为不透明材质');
    if (color.length < 3 || !color.slice(0, 3).every(Number.isFinite)) throw Error('材质颜色无效');
    const material = { color: color.slice(0, 3).map(c => Math.min(1, Math.max(0, c))), texture: Buffer.alloc(0), indices: [] };
    if (!tex) return material;
    if (props.some(p => p.key === '$tex.uvwsrc' && p.semantic === tex.semantic && p.value !== 0)) throw Error('请把基础色贴图映射到第一组 UV');
    const name = tex.value.replaceAll('\\', '/').replace(/^\.\//, '').toLowerCase();
    if (/^\*\d+$/.test(name)) {
        const embedded = scene.textures?.[Number(name.slice(1))];
        if (!embedded || embedded.height !== 0) throw Error('内嵌贴图需使用 PNG 或 JPEG');
        material.texture = Buffer.from(embedded.data, 'base64');
    } else {
        material.texture = images.get(name) ?? images.get(path.posix.basename(name));
        if (!material.texture) throw Error(`缺少基础色贴图 ${name}，请放入模型文件夹`);
    }
    const [width, height] = imagePixels(material.texture);
    if (!width || !height || width > MAX_TEXTURE_EDGE || height > MAX_TEXTURE_EDGE)
        throw Error('单张贴图上限 4096 × 4096，请先降采样');
    material.pixels = width * height;
    return material;
}

function multiply(a, b) {
    if (!b || b.length !== 16 || !b.every(Number.isFinite)) throw Error('节点变换无效');
    const result = new Array(16).fill(0);
    for (let i = 0; i < 4; i++) for (let j = 0; j < 4; j++) {
        for (let k = 0; k < 4; k++) result[i * 4 + j] += a[i * 4 + k] * b[k * 4 + j];
    }
    return result;
}

function bake({ scene, images }, name, meters) {
    const label = Buffer.from(name.trim());
    if (!label.length || label.length > 72 || /[\x00-\x1f\x7f-\x9f<>]/.test(name)) throw Error('名称需为 1–72 字节的纯文本');
    if (!Number.isFinite(meters) || meters < 0.05 || meters > 10) throw Error('--size 最长边需在 0.05 到 10 米之间');
    const vertices = [], materials = new Map(), warnings = new Set();
    const min = [Infinity, Infinity, Infinity], max = [-Infinity, -Infinity, -Infinity];
    let triangles = 0, nodes = 0;
    function visit(node, parent, depth) {
        if (++nodes > 2048 || depth > 64) throw Error('节点数或嵌套层级过多');
        const m = multiply(parent, node.transformation);
        const det = m[0] * (m[5]*m[10] - m[6]*m[9]) - m[1] * (m[4]*m[10] - m[6]*m[8]) + m[2] * (m[4]*m[9] - m[5]*m[8]);
        for (const meshIndex of node.meshes || []) {
            const mesh = scene.meshes[meshIndex];
            const offset = vertices.length / 5;
            const count = mesh.vertices.length / 3;
            if (!Number.isInteger(count) || count < 3 || offset + count > MAX_VERTICES || !det) throw Error('顶点超限或网格无效');
            const index = mesh.materialindex;
            if (!materials.has(index)) materials.set(index, readMaterial(scene, index, images, warnings));
            if (materials.size > MAX_MATERIALS) throw Error('请合并到 8 种材质以内');
            const material = materials.get(index);
            const uv = mesh.texturecoords?.[0];
            if (material.texture.length && (!uv || mesh.numuvcomponents[0] !== 2 || uv.length !== count * 2)) throw Error('贴图需要有效的二维 UV0');
            if (mesh.colors?.length) warnings.add('顶点色请先烘焙到基础色贴图');
            for (let i = 0; i < count; i++) {
                const x = mesh.vertices[3*i], y = mesh.vertices[3*i+1], z = mesh.vertices[3*i+2];
                for (let axis = 0; axis < 3; axis++) {
                    const row = axis * 4;
                    let value = m[row]*x + m[row+1]*y + m[row+2]*z + m[row+3];
                    if (axis === 2) value = -value; // right-handed scene to Unity
                    min[axis] = Math.min(min[axis], value);
                    max[axis] = Math.max(max[axis], value);
                    vertices.push(value);
                }
                vertices.push(uv?.[i*2] ?? 0, uv?.[i*2+1] ?? 0);
            }
            for (const face of mesh.faces) {
                if (face.length !== 3 || !face.every(n => Number.isInteger(n) && n >= 0 && n < count)) throw Error('需要三角网格，请先三角化并移除点和线');
                if (++triangles > MAX_TRIANGLES) throw Error('三角形超过 30,000，请先减面');
                const [a, b, c] = face;
                material.indices.push(offset + a, offset + (det > 0 ? c : b), offset + (det > 0 ? b : c));
            }
        }
        for (const child of node.children || []) visit(child, m, depth + 1);
    }
    visit(scene.rootnode, [1,0,0,0, 0,1,0,0, 0,0,1,0, 0,0,0,1], 0);
    const extents = max.map((v, i) => v - min[i]);
    const scale = meters / Math.max(...extents);
    if (!triangles || !Number.isFinite(scale) || scale <= 0) throw Error('模型没有可见几何');
    const origin = [(max[0]+min[0])/2, min[1], (max[2]+min[2])/2];
    let bytes = 12 + label.length + vertices.length * 4 + triangles * 12;
    let pixels = 0;
    for (const mat of materials.values()) {
        bytes += 20 + mat.texture.length;
        pixels += mat.pixels || 0;
        if (!mat.indices.length) throw Error('空材质组');
    }
    if (bytes > MAX_PACKET_BYTES || pixels > MAX_PACKET_PIXELS)
        throw Error(`模型包超过 ${MAX_PACKET_BYTES / MiB} MiB 或贴图合计超过 ${MAX_PACKET_PIXELS} 像素`);
    if (pixels > HIGH_TEXTURE_PIXELS)
        warnings.add(`贴图合计 ${pixels} 像素，解码后约 ${Math.round(pixels * 4 / MiB)} MiB RGBA，头显端需确认内存`);
    const data = Buffer.alloc(bytes);
    data.write('PSM1');
    data.writeUInt16LE(label.length, 4);
    data.writeUInt16LE(materials.size, 6);
    data.writeUInt32LE(vertices.length / 5, 8);
    let pos = 12 + label.copy(data, 12);
    for (let i = 0; i < vertices.length; i++) {
        const axis = i % 5;
        const v = axis < 3 ? (vertices[i] - origin[axis]) * scale : vertices[i];
        if (!Number.isFinite(v) || Math.abs(v) > 10000) throw Error('坐标或 UV 无效');
        pos = data.writeFloatLE(v, pos);
    }
    for (const material of materials.values()) {
        for (const c of material.color) pos = data.writeFloatLE(c, pos);
        pos = data.writeUInt32LE(material.texture.length, pos);
        pos += material.texture.copy(data, pos);
        pos = data.writeUInt32LE(material.indices.length, pos);
        for (const index of material.indices) pos = data.writeUInt32LE(index, pos);
    }
    return { data, warnings, triangles, size: extents.map(v => (v * scale).toFixed(3)).join(' × ') };
}

async function main(args) {
    let out = path.join(root, 'UserData', 'Models');
    let name, meters = 1;
    const files = [];
    for (let i = 0; i < args.length; i++) {
        if (['--out', '--name', '--size'].includes(args[i]) && (!args[i+1] || args[i+1].startsWith('--')))
            throw Error(`${args[i]} 缺少参数`);
        if (args[i] === '--out') out = path.resolve(args[++i]);
        else if (args[i] === '--size') meters = Number(args[++i]);
        else if (args[i] === '--name') name = args[++i];
        else if (args[i].startsWith('--')) throw Error('用法：node Tools/Import-Model.cjs [模型路径] [--size 最长边米数] [--name 名称] [--out 模型库目录]');
        else files.push(path.resolve(args[i]));
    }
    if (!files.length) {
        const inbox = path.join(root, 'Imports');
        ensureLocalDirectory(inbox);
        files.push(...collect(inbox, formats).map(f => path.join(inbox, f)));
        if (!files.length) throw Error(`请把 GLB、FBX 或 OBJ 和配套贴图放进 ${inbox}，每个模型单独一个文件夹`);
    }
    if (name && files.length !== 1) throw Error('--name 仅适用于单个文件');
    ensureLocalDirectory(out);
    const assimp = await loadAssimp();
    for (const file of files) {
        try {
            const model = bake(parseSource(assimp, file), name ?? path.parse(file).name, meters);
            const target = path.join(out, hash(model.data) + '.pmodel');
            for (const warning of model.warnings) console.warn(`${path.basename(file)} · ${warning}`);
            if (!fs.existsSync(target) || !fs.readFileSync(target).equals(model.data)) writeAtomic(target, model.data);
            console.log(`${path.basename(file)} · ${model.triangles} 三角形 · 宽 × 高 × 深 ${model.size} m\n${target}`);
        } catch (error) {
            console.error(`${file} · ${error.message || error}`);
            process.exitCode = 1;
        }
    }
}

if (require.main === module) main(process.argv.slice(2)).catch(error => {
    console.error(error.message || error);
    process.exitCode = 1;
});
