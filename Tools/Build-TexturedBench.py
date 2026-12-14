"""Rebuild the authored bench mesh and prefab using the Python standard library.

Run with `python -B Tools/Build-TexturedBench.py` from the repository. Textures
are separately sourced CC0 photographs listed in Documents/ThirdPartyAssets.csv.
This writes only Project/Assets beneath the selected repository root.
"""

import argparse
import hashlib
import math
from pathlib import Path
import re
import struct
import uuid


def stable_guid(name):
    return uuid.uuid5(uuid.NAMESPACE_URL, "jiangnan/textured-bench/" + name).hex


def number(value):
    return format(value, ".9g")


def vector(value):
    return "{x: " + number(value[0]) + ", y: " + number(value[1]) + ", z: " + number(value[2]) + "}"


def write_asset(root, relative, text, importer="NativeFormatImporter", main_id=None):
    path = root / relative
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(re.sub(r"(?m)[ \t]+$", "", text), encoding="utf-8", newline="\n")
    metadata = f"fileFormatVersion: 2\nguid: {stable_guid(relative)}\n{importer}:\n  externalObjects: {{}}\n"
    if main_id is not None:
        metadata += f"  mainObjectFileID: {main_id}\n"
    metadata += "  userData:\n  assetBundleName:\n  assetBundleVariant:\n"
    Path(str(path) + ".meta").write_text(metadata, encoding="utf-8", newline="\n")


def write_folder_metadata(root, relative):
    path = root / relative
    path.mkdir(parents=True, exist_ok=True)
    metadata_path = Path(str(path) + ".meta")
    if metadata_path.exists():
        metadata = metadata_path.read_text(encoding="utf-8")
        metadata_path.write_text(re.sub(r"(?m)[ \t]+$", "", metadata), encoding="utf-8", newline="\n")
    else:
        metadata_path.write_text(f"fileFormatVersion: 2\nguid: {stable_guid(relative)}\nfolderAsset: yes\nDefaultImporter:\n  externalObjects: {{}}\n  userData:\n  assetBundleName:\n  assetBundleVariant:\n", encoding="utf-8", newline="\n")


def make_mesh():
    vertices = []
    indices = [[], []]

    def face(points, material, normal):
        start = len(vertices)
        # A world-metre projection keeps the grain running along each plank.
        axis = max(range(3), key=lambda i: abs(normal[i]))
        uv_axes = [(2, 1), (0, 2), (0, 1)][axis]
        for point in points:
            uv = (point[uv_axes[0]] * 1.3, point[uv_axes[1]] * 2.6)
            vertices.append((point, normal, uv))
        for triangle in range(1, len(points) - 1):
            indices[material].extend((start, start + triangle, start + triangle + 1))

    def bevel_box(center, size, bevel, material):
        half = [side / 2 for side in size]
        inner = [side - bevel for side in half]

        def emit(local_points, normal):
            points = [tuple(local[i] + center[i] for i in range(3)) for local in local_points]
            a, b, c = points[:3]
            ab = [b[i] - a[i] for i in range(3)]
            ac = [c[i] - a[i] for i in range(3)]
            cross = (ab[1] * ac[2] - ab[2] * ac[1], ab[2] * ac[0] - ab[0] * ac[2], ab[0] * ac[1] - ab[1] * ac[0])
            if sum(cross[i] * normal[i] for i in range(3)) < 0:
                points.reverse()
            face(points, material, normal)

        for axis in range(3):
            u, v = [i for i in range(3) if i != axis]
            for sign in (-1, 1):
                normal = [0.0, 0.0, 0.0]
                normal[axis] = sign
                ring = [(-inner[u], -inner[v]), (inner[u], -inner[v]),
                        (inner[u], inner[v]), (-inner[u], inner[v])]
                points = []
                for x, y in ring:
                    point = [0.0, 0.0, 0.0]
                    point[axis], point[u], point[v] = sign * half[axis], x, y
                    points.append(point)
                emit(points, normal)

        # Twelve edge chamfers join the inset rectangular faces.
        for along in range(3):
            u, v = [i for i in range(3) if i != along]
            for su in (-1, 1):
                for sv in (-1, 1):
                    points = []
                    for end, outer_axis in ((-1, u), (1, u), (1, v), (-1, v)):
                        point = [0.0, 0.0, 0.0]
                        point[along] = end * inner[along]
                        point[u] = su * (half[u] if outer_axis == u else inner[u])
                        point[v] = sv * (half[v] if outer_axis == v else inner[v])
                        points.append(point)
                    normal = [0.0, 0.0, 0.0]
                    normal[u], normal[v] = su / math.sqrt(2), sv / math.sqrt(2)
                    emit(points, normal)

        for sx in (-1, 1):
            for sy in (-1, 1):
                for sz in (-1, 1):
                    signs = (sx, sy, sz)
                    points = [tuple(signs[i] * (half[i] if i == axis else inner[i]) for i in range(3)) for axis in range(3)]
                    emit(points, tuple(sign / math.sqrt(3) for sign in signs))

    # Stone trestles and feet, four open seat slats, apron rails and a low back.
    for x in (-0.51, 0.51):
        bevel_box((x, 0.055, 0), (0.24, 0.11, 0.42), 0.014, 1)
        bevel_box((x, 0.195, 0), (0.17, 0.17, 0.30), 0.012, 1)
        bevel_box((x, 0.305, 0), (0.22, 0.05, 0.37), 0.008, 1)
        bevel_box((x, 0.43, -0.19), (0.055, 0.24, 0.055), 0.005, 0)
    for z in (-0.18, 0.18):
        bevel_box((0, 0.28, z), (1.30, 0.09, 0.045), 0.006, 0)
    for z in (-0.16875, -0.05625, 0.05625, 0.16875):
        bevel_box((0, 0.35, z), (1.40, 0.045, 0.105), 0.006, 0)
    bevel_box((0, 0.44, -0.19), (1.30, 0.055, 0.045), 0.006, 0)
    bevel_box((0, 0.52, -0.19), (1.40, 0.06, 0.055), 0.007, 0)
    return vertices, indices


def bounds(vertices):
    minimum = [min(vertex[0][i] for vertex in vertices) for i in range(3)]
    maximum = [max(vertex[0][i] for vertex in vertices) for i in range(3)]
    return [sum(pair) / 2 for pair in zip(minimum, maximum)], [(hi - lo) / 2 for lo, hi in zip(minimum, maximum)]


def mesh_yaml(template, vertices, indices):
    center, extent = bounds(vertices)
    submeshes = []
    offset = 0
    for triangles in indices:
        submeshes.append(f"""  - serializedVersion: 2
    firstByte: {offset}
    indexCount: {len(triangles)}
    topology: 0
    baseVertex: 0
    firstVertex: 0
    vertexCount: {len(vertices)}
    localAABB:
      m_Center: {vector(center)}
      m_Extent: {vector(extent)}
""")
        offset += len(triangles) * 2
    data = bytearray()
    for point, normal, uv in vertices:
        data += struct.pack("<3f3f4f4B2f2f", *point, *normal, 1, 0, 0, 1, 255, 255, 255, 255, *uv, 0, 0)
    result = template.replace("m_Name: builtin_yard_bench", "m_Name: TexturedGardenBench")
    result = re.sub(r"  m_SubMeshes:\n.*?(?=  m_Shapes:)", "  m_SubMeshes:\n" + "".join(submeshes), result, flags=re.S)
    result = re.sub(r"  m_IndexBuffer:.*", "  m_IndexBuffer: " + struct.pack("<" + "H" * sum(map(len, indices)), *sum(indices, [])).hex(), result)
    result = re.sub(r"    m_VertexCount: \d+", f"    m_VertexCount: {len(vertices)}", result)
    result = re.sub(r"    m_DataSize: \d+", f"    m_DataSize: {len(data)}", result)
    result = re.sub(r"    _typelessdata:.*", "    _typelessdata: " + data.hex(), result)
    result = re.sub(r"  m_LocalAABB:\n    m_Center:.*\n    m_Extent:.*", f"  m_LocalAABB:\n    m_Center: {vector(center)}\n    m_Extent: {vector(extent)}", result)
    return result


def material_yaml(name, texture):
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!21 &2100000
Material:
  serializedVersion: 8
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_Name: {name}
  m_Shader: {{fileID: 46, guid: 0000000000000000f000000000000000, type: 0}}
  m_ValidKeywords: []
  m_InvalidKeywords: []
  m_LightmapFlags: 4
  m_EnableInstancingVariants: 1
  m_DoubleSidedGI: 0
  m_CustomRenderQueue: -1
  stringTagMap: {{}}
  disabledShaderPasses: []
  m_SavedProperties:
    serializedVersion: 3
    m_TexEnvs:
    - _MainTex:
        m_Texture: {{fileID: 2800000, guid: {stable_guid(texture)}, type: 3}}
        m_Scale: {{x: 1, y: 1}}
        m_Offset: {{x: 0, y: 0}}
    m_Ints: []
    m_Floats:
    - _Glossiness: 0.18
    - _Metallic: 0
    - _Mode: 0
    - _SrcBlend: 1
    - _DstBlend: 0
    - _ZWrite: 1
    m_Colors:
    - _Color: {{r: 1, g: 1, b: 1, a: 1}}
    - _EmissionColor: {{r: 0, g: 0, b: 0, a: 1}}
  m_BuildTextureStacks: []
"""


def prefab_yaml(mesh, wood, stone):
    return f"""%YAML 1.1
%TAG !u! tag:unity3d.com,2011:
--- !u!1 &100000
GameObject:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  serializedVersion: 6
  m_Component:
  - component: {{fileID: 400000}}
  - component: {{fileID: 3300000}}
  - component: {{fileID: 2300000}}
  m_Layer: 0
  m_Name: Textured Garden Bench
  m_TagString: Untagged
  m_Icon: {{fileID: 0}}
  m_NavMeshLayer: 0
  m_StaticEditorFlags: 0
  m_IsActive: 1
--- !u!4 &400000
Transform:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 100000}}
  serializedVersion: 2
  m_LocalRotation: {{x: 0, y: 0, z: 0, w: 1}}
  m_LocalPosition: {{x: 0, y: 0, z: 0}}
  m_LocalScale: {{x: 1, y: 1, z: 1}}
  m_ConstrainProportionsScale: 0
  m_Children: []
  m_Father: {{fileID: 0}}
  m_LocalEulerAnglesHint: {{x: 0, y: 0, z: 0}}
--- !u!33 &3300000
MeshFilter:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 100000}}
  m_Mesh: {{fileID: 4300000, guid: {stable_guid(mesh)}, type: 2}}
--- !u!23 &2300000
MeshRenderer:
  m_ObjectHideFlags: 0
  m_CorrespondingSourceObject: {{fileID: 0}}
  m_PrefabInstance: {{fileID: 0}}
  m_PrefabAsset: {{fileID: 0}}
  m_GameObject: {{fileID: 100000}}
  m_Enabled: 1
  m_CastShadows: 0
  m_ReceiveShadows: 0
  m_DynamicOccludee: 1
  m_StaticShadowCaster: 0
  m_MotionVectors: 1
  m_LightProbeUsage: 1
  m_ReflectionProbeUsage: 1
  m_RayTracingMode: 2
  m_RayTraceProcedural: 0
  m_RenderingLayerMask: 1
  m_RendererPriority: 0
  m_Materials:
  - {{fileID: 2100000, guid: {stable_guid(wood)}, type: 2}}
  - {{fileID: 2100000, guid: {stable_guid(stone)}, type: 2}}
  m_StaticBatchInfo:
    firstSubMesh: 0
    subMeshCount: 0
  m_StaticBatchRoot: {{fileID: 0}}
  m_ProbeAnchor: {{fileID: 0}}
  m_LightProbeVolumeOverride: {{fileID: 0}}
  m_ScaleInLightmap: 1
  m_ReceiveGI: 1
  m_PreserveUVs: 1
  m_IgnoreNormalsForChartDetection: 0
  m_ImportantGI: 0
  m_StitchLightmapSeams: 1
  m_SelectedEditorRenderState: 3
  m_MinimumChartSize: 4
  m_AutoUVMaxDistance: 0.5
  m_AutoUVMaxAngle: 89
  m_LightmapParameters: {{fileID: 0}}
  m_SortingLayerID: 0
  m_SortingLayer: 0
  m_SortingOrder: 0
  m_AdditionalVertexStreams: {{fileID: 0}}
"""


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--root", type=Path, default=Path(__file__).resolve().parents[1])
    args = parser.parse_args()
    root = args.root.resolve()
    if not (root / "Project/Assets/_Project/Runtime/Networking/RegisteredAssetPresentation.cs").is_file():
        parser.error("Select the existing Jiangnan source repository")
    art = "Project/Assets/Art/GardenBench"
    mesh = art + "/TexturedGardenBench.asset"
    wood = art + "/BenchWood.mat"
    stone = art + "/BenchStone.mat"
    wood_texture = art + "/teak_veneer_diff_1k.jpg"
    stone_texture = art + "/rock_boulder_dry_diff_1k.jpg"
    write_folder_metadata(root, "Project/Assets/Art")
    write_folder_metadata(root, art)
    expected_hashes = (
        "ba501180029ec8804e430177e4d67446da23a3be4d5dbad94a498de070324275",
        "20f653a42fb24f42aa40641663070d578678da49af18cc1049dbdd4ed8679f3c",
    )
    for texture, expected_hash in zip((wood_texture, stone_texture), expected_hashes):
        size = (root / texture).stat().st_size
        if not 0 < size <= 1048576:
            raise ValueError(f"Texture exceeds the image limit: {texture} ({size} bytes)")
        if hashlib.sha256((root / texture).read_bytes()).hexdigest() != expected_hash:
            raise ValueError(f"Texture differs from the recorded source: {texture}")
        metadata_path = Path(str(root / texture) + ".meta")
        metadata = metadata_path.read_text(encoding="utf-8")
        metadata = re.sub(r"(?m)^guid: .*$", "guid: " + stable_guid(texture), metadata)
        metadata_path.write_text(re.sub(r"(?m)[ \t]+$", "", metadata), encoding="utf-8", newline="\n")
    vertices, indices = make_mesh()
    template = (root / "Project/Assets/Resources/GardenModels/builtin_yard_bench.asset").read_text(encoding="utf-8")
    write_asset(root, mesh, mesh_yaml(template, vertices, indices), main_id=4300000)
    write_asset(root, wood, material_yaml("Bench Wood", wood_texture), main_id=2100000)
    write_asset(root, stone, material_yaml("Bench Stone", stone_texture), main_id=2100000)
    write_asset(root, "Project/Assets/Resources/GardenPrefabs/builtin_yard_bench.prefab", prefab_yaml(mesh, wood, stone), importer="PrefabImporter")
    print(f"Rebuilt bench with {len(vertices)} vertices, {sum(map(len, indices)) // 3} triangles and two material slots")


if __name__ == "__main__":
    main()
