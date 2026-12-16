// Original continuous equirectangular landscapes, built with Node's standard library.
const fs = require('node:fs');
const path = require('node:path');
const zlib = require('node:zlib');
const width = 2048;
const height = width / 2;
const resources = path.resolve(__dirname, '../Project/Assets/Resources');
const tau = Math.PI * 2;
const saturate = value => Math.max(0, Math.min(1, value));
const blend = (a, b, amount) => a.map((v, i) => v + (b[i] - v) * saturate(amount));
const smooth = t => t * t * (3 - 2 * t);
function noise(x, y, period) {
    const hash = (i, j) => {
        const v = Math.sin(((i + period) % period) * 119.811 + j * 37.759) * 49731.1601;
        return v - Math.floor(v);
    };
    const i = Math.floor(x), j = Math.floor(y);
    const u = smooth(x - i), v = smooth(y - j);
    const row = k => hash(i, k) * (1 - u) + hash(i + 1, k) * u;
    return row(j) * (1 - v) + row(j + 1) * v;
}
function landscape(u, v, dusk) {
    const azimuth = (u - 0.58) * tau;
    const elevation = (0.5 - v) * Math.PI;
    const sunElevation = dusk ? 0.17 : 0.43;
    const glare = Math.max(0, Math.cos(azimuth) * Math.cos(elevation) * Math.cos(sunElevation) +
        Math.sin(elevation) * Math.sin(sunElevation));
    const horizon = dusk ? [247, 176, 137] : [217, 232, 223];
    const zenith = dusk ? [31, 51, 98] : [45, 116, 177];
    const lower = dusk ? [63, 81, 95] : [135, 161, 148];
    let color = blend(horizon, zenith, 1 - Math.exp(-Math.max(elevation, 0) * 2.35));
    color = blend(color, [255, 214, 151], glare ** 28 * (dusk ? .58 : .21));
    if (elevation > 0 && elevation < 1.5) {
        let density = 0;
        for (let octave = 0; octave < 6; octave++) {
            const frequency = 12 * 2 ** octave;
            density += noise(u * frequency, v * frequency * 2.8 + (dusk ? 9 : 3), frequency) / 2 ** octave;
        }
        const alpha = smooth(saturate((density - 1) * 2.1)) * saturate(elevation * 7) * saturate(1.5 - elevation);
        color = blend(color, dusk ? [239, 173, 163] : [255, 255, 253], alpha * .77);
    }
    color = blend(color, [255, 247, 201], .64 * glare ** 630 + saturate((glare - .99978) * 18000));
    for (let layer = 0; layer < 4; layer++) {
        const ridge = .087 - .034 * layer + .053 * Math.sin(azimuth * (4 + layer) + layer) +
            .079 * noise(u * 35, layer + 73, 35) + .019 * noise(u * 140, layer + 51, 140) +
            .006 * noise(u * 423, 98 + layer, 423);
        if (elevation < ridge) {
            const haze = Math.exp((elevation - ridge) * 18);
            color = blend(horizon, lower, .24 + layer * .19 + haze * .13);
        }
    }
    return blend(color, lower, -elevation * 7);
}
function chunk(name, data) {
    const bytes = Buffer.alloc(12 + data.length);
    bytes.writeUInt32BE(data.length);
    bytes.write(name, 4, 'ascii');
    data.copy(bytes, 8);
    let crc = -1;
    for (const value of bytes.subarray(4, -4)) {
        crc ^= value;
        for (let i = 0; i < 8; i++) crc = (crc >>> 1) ^ ((crc & 1) ? 0xedb88320 : 0);
    }
    bytes.writeUInt32BE((crc ^ -1) >>> 0, bytes.length - 4);
    return bytes;
}
function generate(name, dusk) {
    const header = Buffer.alloc(13);
    header.writeUInt32BE(width);
    header.writeUInt32BE(height, 4);
    header[8] = 8;
    header[9] = 2;
    const stride = 1 + width * 3;
    const data = Buffer.alloc(height * stride);
    for (let row = 0; row < height; row++) {
        let offset = row * stride + 1;
        for (let col = 0; col < width; col++) {
            const rgb = landscape(col / (width - 1), row / (height - 1), dusk);
            for (const channel of rgb) data[offset++] = Math.round(channel);
        }
        if (!data.subarray(row * stride + 1, row * stride + 4).equals(data.subarray(offset - 3, offset)))
            throw new Error(`Longitude seam at ${row}`);
    }
    const png = Buffer.concat([Buffer.from('89504e470d0a1a0a', 'hex'), chunk('IHDR', header),
        chunk('IDAT', zlib.deflateSync(data, {level: 9})), chunk('IEND', Buffer.alloc(0))]);
    fs.writeFileSync(path.join(resources, name + '.png'), png);
    console.log(name, width, height, png.length, 'bytes, all longitude seams matched');
}
generate('WorldDay', false);
generate('WorldDusk', true);
