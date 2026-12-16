using System;
using System.Collections.Generic;
using System.IO;
using Jiangnan.Domain;

namespace Jiangnan.Networking
{
    // The transport sends at most one index page or object page per client request.
    // Entity version zero and tile revision -1 are tombstones only inside a delta.
    internal static class RoomWorldSync
    {
        internal const int Protocol = 1;
        internal const int TilesPerPage = 512;
        internal const int ObjectsPerPage = 96;
        internal const int TilesPerRequest = 32;

        private static SpaceDocument Header(SpaceDocument source) => new SpaceDocument
        {
            documentId = source.documentId,
            documentEpoch = source.documentEpoch,
            revision = source.revision,
            templateId = source.templateId,
            templateVersion = source.templateVersion,
            environmentPreset = source.environmentPreset,
            tiles = new List<WorldTile>()
        };

        private static Dictionary<long, List<SceneEntity>> Group(SpaceDocument source)
        {
            var groups = new Dictionary<long, List<SceneEntity>>();
            foreach (SceneEntity entity in source.entities)
            {
                long key = WorldMap.Key(entity.transform.positionMeters);
                if (!groups.TryGetValue(key, out List<SceneEntity> contents))
                {
                    contents = new List<SceneEntity>();
                    groups.Add(key, contents);
                }
                contents.Add(entity);
            }
            return groups;
        }

        internal static SpaceDocument Delta(SpaceDocument before, SpaceDocument after)
        {
            if (!WorldMap.IsOpen(before) || !WorldMap.IsOpen(after) || before.documentEpoch != after.documentEpoch ||
                after.revision != before.revision + 1) return null;
            SpaceDocument delta = Header(after);
            var previous = new Dictionary<string, SceneEntity>(StringComparer.Ordinal);
            foreach (SceneEntity item in before.entities) previous.Add(item.entityId, item);
            var counts = new Dictionary<long, int>();
            foreach (SceneEntity item in after.entities)
            {
                long key = WorldMap.Key(item.transform.positionMeters);
                counts.TryGetValue(key, out int count);
                counts[key] = count + 1;
                if (!previous.TryGetValue(item.entityId, out SceneEntity prior) || prior.entityVersion != item.entityVersion)
                    delta.entities.Add(item.Clone());
                previous.Remove(item.entityId);
            }
            foreach (string deleted in previous.Keys) delta.entities.Add(new SceneEntity { entityId = deleted });
            foreach (WorldTile tile in after.tiles)
            {
                if (before.Tile(tile.x, tile.z)?.revision == tile.revision) continue;
                counts.TryGetValue(WorldMap.Key(tile.x, tile.z), out int count);
                delta.tiles.Add(new WorldTile { x = tile.x, z = tile.z, revision = tile.revision, objectCount = count });
            }
            foreach (WorldTile tile in before.tiles)
                if (after.Tile(tile.x, tile.z) == null) delta.tiles.Add(new WorldTile { x = tile.x, z = tile.z, revision = -1 });
            if (delta.entities.Count > ObjectsPerPage || delta.tiles.Count > TilesPerPage) return null;
            return delta;
        }

        internal static SpaceDocument ApplyDelta(SpaceDocument before, SpaceDocument delta)
        {
            if (!WorldMap.IsOpen(before) || !WorldMap.IsOpen(delta) || before.documentEpoch != delta.documentEpoch ||
                before.documentId != delta.documentId || delta.revision != before.revision + 1 || delta.schemaVersion != 1 ||
                delta.templateVersion != before.templateVersion || delta.tiles == null || delta.entities == null ||
                delta.entities.Count > ObjectsPerPage || delta.tiles.Count > TilesPerPage) return null;
            SpaceDocument next = before.Clone();
            next.revision = delta.revision;
            next.environmentPreset = delta.environmentPreset;
            var changed = new HashSet<long>();
            foreach (WorldTile patch in delta.tiles)
            {
                if (patch == null || !changed.Add(WorldMap.Key(patch.x, patch.z))) return null;
                WorldTile old = next.Tile(patch.x, patch.z);
                if (patch.revision == -1)
                {
                    if (old == null) return null;
                    next.tiles.Remove(old);
                }
                else if (old == null)
                {
                    if (patch.revision != 1) return null;
                    next.tiles.Add(patch.Clone());
                }
                else
                {
                    if (patch.revision != old.revision + 1) return null;
                    old.revision = patch.revision;
                    old.contentHash = null;
                    old.objectCount = patch.objectCount;
                }
            }
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity patch in delta.entities)
            {
                if (patch == null || !ids.Add(patch.entityId)) return null;
                int index = next.entities.FindIndex(entity => entity.entityId == patch.entityId);
                if (index >= 0 && !changed.Contains(WorldMap.Key(next.entities[index].transform.positionMeters))) return null;
                if (patch.entityVersion == 0)
                {
                    if (index == -1) return null;
                    next.entities.RemoveAt(index);
                    continue;
                }
                if (patch.entityVersion < 1 || patch.transform == null || !changed.Contains(WorldMap.Key(patch.transform.positionMeters))) return null;
                if (index < 0) next.entities.Add(patch.Clone());
                else
                {
                    if (patch.entityVersion != next.entities[index].entityVersion + 1) return null;
                    next.entities[index] = patch.Clone();
                }
            }
            if (WorldMap.Validate(next) != null) return null;
            var groups = Group(next);
            foreach (WorldTile patch in delta.tiles)
            {
                groups.TryGetValue(WorldMap.Key(patch.x, patch.z), out List<SceneEntity> contents);
                if ((contents?.Count ?? 0) != patch.objectCount) return null;
            }
            return next;
        }

        internal sealed class Sender
        {
            internal readonly SpaceDocument Source;
            internal readonly RoomWireMessage Context;
            private readonly Dictionary<long, List<SceneEntity>> objects;
            private readonly string[] assets;

            internal Sender(SpaceDocument source, RoomWireMessage envelope)
            {
                Source = source;
                Context = envelope.Clone();
                Context.snapshot = null;
                Context.worldPurpose = envelope.kind;
                Context.worldProtocol = Protocol;
                Context.commandId = Guid.NewGuid().ToString("N");
                Context.templateId = source.templateId;
                Context.templateVersion = source.templateVersion;
                Context.revision = source.revision;
                Context.documentEpoch = source.documentEpoch;
                objects = Group(source);
                var ids = new HashSet<string>(StringComparer.Ordinal);
                foreach (SceneEntity entity in source.entities)
                {
                    ids.Add(entity.assetId);
                    if (!string.IsNullOrEmpty(entity.craft?.skin)) ids.Add(entity.craft.skin);
                }
                assets = new string[ids.Count];
                ids.CopyTo(assets);
                Array.Sort(assets, StringComparer.Ordinal);
            }

            internal RoomWireMessage Index(int offset)
            {
                if (offset < 0 || offset >= Source.tiles.Count || offset % TilesPerPage != 0) throw new InvalidDataException("地块清单页码无效。");
                RoomWireMessage page = Context.Clone();
                page.kind = RoomMessageKind.WorldIndex;
                page.worldOffset = offset;
                page.snapshot = Header(Source);
                if (offset == 0) page.worldAssets = assets;
                int end = Math.Min(Source.tiles.Count, offset + TilesPerPage);
                for (int i = offset; i < end; i++)
                {
                    WorldTile tile = Source.tiles[i].Clone();
                    tile.contentHash = null;
                    objects.TryGetValue(WorldMap.Key(tile.x, tile.z), out List<SceneEntity> group);
                    tile.objectCount = group?.Count ?? 0;
                    page.snapshot.tiles.Add(tile);
                }
                page.worldFinal = end == Source.tiles.Count;
                return page;
            }

            internal RoomWireMessage Respond(RoomWireMessage request)
            {
                if (request.kind != RoomMessageKind.WorldRequest)
                    throw new InvalidDataException("地块请求类型无效。");
                if (request.commandId != Context.commandId || request.documentEpoch != Context.documentEpoch ||
                    request.revision != Source.revision || request.worldProtocol != Protocol || request.worldOffset < 0)
                    throw new InvalidDataException("分区请求与传输版本不符。");
                if (request.snapshot?.tiles == null || request.snapshot.tiles.Count == 0) return Index(request.worldOffset);
                if (request.snapshot.tiles.Count > TilesPerRequest) throw new InvalidDataException("请求的分区数过多。");
                var page = Context.Clone();
                page.kind = RoomMessageKind.WorldBlocks;
                page.snapshot = Header(Source);
                page.worldOffset = request.worldOffset;
                int position = 0;
                foreach (WorldTile tile in request.snapshot.tiles)
                {
                    if (tile == null || Source.Tile(tile.x, tile.z)?.revision != tile.revision ||
                        !objects.TryGetValue(WorldMap.Key(tile.x, tile.z), out List<SceneEntity> group))
                        throw new InvalidDataException("请求的分区或分区修订无效。");
                    int start = Math.Max(request.worldOffset - position, 0);
                    int count = Math.Min(group.Count - start, ObjectsPerPage - page.snapshot.entities.Count);
                    for (int i = 0; i < count; i++) page.snapshot.entities.Add(group[start + i].Clone());
                    position += group.Count;
                }
                if (page.snapshot.entities.Count == 0) throw new InvalidDataException("分区请求偏移越界。");
                page.worldFinal = page.worldOffset + page.snapshot.entities.Count == position;
                return page;
            }
        }

        internal sealed class Receiver
        {
            private readonly SpaceDocument prior;
            private readonly PositionMeters focus;
            private readonly List<WorldTile> missing = new List<WorldTile>();
            private readonly Dictionary<long, int> remaining = new Dictionary<long, int>();
            private readonly HashSet<string> assets;
            private int offset, cursor, firstBatch;
            private bool indexed;
            private readonly SpaceDocument candidate;
            internal readonly RoomWireMessage Context;
            internal int Downloaded { get; private set; }
            internal int ResidentTileCount => indexed ? candidate.tiles.Count - missing.Count + cursor : 0;
            internal int TotalTileCount => candidate.tiles.Count;

            // Only expose fully received tiles. A large tile can take several consecutive pages.
            internal SpaceDocument NearPreview()
            {
                if (firstBatch == 0 || cursor != firstBatch || offset != 0 || cursor == missing.Count) return null;
                SpaceDocument preview = candidate.Clone();
                for (int i = cursor; i < missing.Count; ++i)
                    preview.Tile(missing[i].x, missing[i].z).loading = true;
                return preview;
            }

            internal Receiver(RoomWireMessage first, SpaceDocument prior, PositionMeters focus)
            {
                if (first.kind != RoomMessageKind.WorldIndex || first.worldOffset != 0 || !WorldMap.IsOpen(first.snapshot) ||
                    first.worldProtocol != Protocol || first.worldAssets == null || string.IsNullOrEmpty(first.commandId))
                    throw new InvalidDataException("开放世界清单缺少版本或资源表。");
                Context = first.Clone();
                Context.kind = first.worldPurpose;
                Context.snapshot = null;
                assets = new HashSet<string>(first.worldAssets, StringComparer.Ordinal);
                candidate = Header(first.snapshot);
                this.focus = focus;
                this.prior = prior?.documentEpoch == candidate.documentEpoch && prior.documentId == candidate.documentId ? prior : null;
            }

            internal RoomWireMessage Receive(RoomWireMessage page, string client)
            {
                if (page.commandId != Context.commandId || page.worldProtocol != Protocol || page.sessionId != Context.sessionId ||
                    page.documentEpoch != candidate.documentEpoch || page.revision != candidate.revision || page.snapshot == null ||
                    page.snapshot.documentEpoch != candidate.documentEpoch || page.snapshot.revision != candidate.revision ||
                    page.snapshot.documentId != candidate.documentId || page.worldPurpose != Context.kind || page.clientId != "pc")
                    throw new InvalidDataException("分区传输中作品版本发生变化。");
                var request = new RoomWireMessage
                {
                    kind = RoomMessageKind.WorldRequest, clientId = client, worldProtocol = Protocol,
                    sessionId = page.sessionId, documentEpoch = page.documentEpoch, revision = page.revision, commandId = Context.commandId,
                    applicationVersion = page.applicationVersion, catalogVersion = page.catalogVersion, snapshot = Header(candidate)
                };
                if (!indexed)
                {
                    if (page.kind != RoomMessageKind.WorldIndex || page.worldOffset != candidate.tiles.Count || page.snapshot.tiles == null ||
                        page.snapshot.tiles.Count == 0 || page.snapshot.tiles.Count > TilesPerPage) throw new InvalidDataException("地块清单不连续。");
                    foreach (WorldTile tile in page.snapshot.tiles) candidate.tiles.Add(tile.Clone());
                    if (!page.worldFinal) { request.worldOffset = candidate.tiles.Count; return request; }
                    Prepare();
                    indexed = true;
                }
                else ReadBlocks(page);
                if (cursor == missing.Count)
                {
                    Context.snapshot = candidate;
                    request.kind = RoomMessageKind.WorldReady;
                    return request;
                }
                request.worldOffset = offset;
                int end = cursor == 0 && firstBatch > 0 ? firstBatch : Math.Min(cursor + TilesPerRequest, missing.Count);
                for (int i = cursor; i < end; i++)
                {
                    WorldTile tile = missing[i];
                    request.snapshot.tiles.Add(tile.Clone());
                    if (offset == 0) remaining.Add(WorldMap.Key(tile.x, tile.z), tile.objectCount);
                }
                return request;
            }

            private void Prepare()
            {
                string error = WorldMap.Validate(candidate);
                if (error != null) throw new InvalidDataException(error);
                var cached = prior == null ? null : Group(prior);
                foreach (WorldTile tile in candidate.tiles)
                {
                    if (tile.objectCount == 0) continue;
                    if (prior != null && prior.Tile(tile.x, tile.z)?.revision == tile.revision &&
                        cached.TryGetValue(WorldMap.Key(tile.x, tile.z), out List<SceneEntity> group) && group.Count == tile.objectCount)
                    {
                        foreach (SceneEntity entity in group) candidate.entities.Add(entity.Clone());
                    }
                    else missing.Add(tile);
                }
                int cx = WorldMap.TileAt(focus.x), cz = WorldMap.TileAt(focus.z);
                long Distance(WorldTile tile) => Math.Max(Math.Abs((long)tile.x - cx), Math.Abs((long)tile.z - cz));
                missing.Sort((a, b) => Distance(a).CompareTo(Distance(b)));
                if (prior == null && missing.Count > 1)
                {
                    // Request the focus and its immediate neighbours before negotiating distant models.
                    while (firstBatch < missing.Count && Distance(missing[firstBatch]) <= 1) firstBatch++;
                    if (firstBatch == 0) firstBatch = 1;
                }
            }

            private void ReadBlocks(RoomWireMessage page)
            {
                if (page.kind != RoomMessageKind.WorldBlocks || page.worldOffset != offset || page.snapshot.entities == null ||
                    page.snapshot.entities.Count == 0 || page.snapshot.entities.Count > ObjectsPerPage) throw new InvalidDataException("分区物件页不连续。");
                foreach (SceneEntity entity in page.snapshot.entities)
                {
                    if (entity?.transform == null || !assets.Contains(entity.assetId) ||
                        !string.IsNullOrEmpty(entity.craft?.skin) && !assets.Contains(entity.craft.skin))
                        throw new InvalidDataException("地块引用未登记的资源。");
                    long key = WorldMap.Key(entity.transform.positionMeters);
                    if (!remaining.TryGetValue(key, out int count) || count <= 0) throw new InvalidDataException("收到未请求的分区物件。");
                    remaining[key] = count - 1;
                    candidate.entities.Add(entity.Clone());
                    offset++;
                    Downloaded++;
                }
                if (!page.worldFinal) return;
                foreach (int count in remaining.Values) if (count != 0) throw new InvalidDataException("分区物件不完整。");
                cursor += remaining.Count;
                remaining.Clear();
                offset = 0;
            }
        }
    }
}
