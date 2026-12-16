using System;
using System.Collections.Generic;
using System.Threading;

namespace Jiangnan.Domain
{
    public sealed partial class SpaceAuthority
    {
        public const int MaximumRememberedCommands = 8192;
        public const int MaximumUndoHistory = 30;
        private const double LeaseDurationSeconds = 5.0;

        private readonly AssetCatalog catalog;
        private readonly SpaceRules baseRules;
        private SpaceRules rules;
        private readonly IMonotonicClock clock;
        private readonly int ownerThreadId;
        private readonly Dictionary<string, SceneEntity> entities = new Dictionary<string, SceneEntity>(StringComparer.Ordinal);
        private readonly Dictionary<string, Lease> leases = new Dictionary<string, Lease>(StringComparer.Ordinal);
        private readonly Dictionary<string, RememberedCommand> commandResults = new Dictionary<string, RememberedCommand>(StringComparer.Ordinal);
        private readonly HashSet<string> usedEntityIds = new HashSet<string>(StringComparer.Ordinal);
        private readonly List<HistoryEntry> history = new List<HistoryEntry>();
        private readonly Dictionary<string, PositionMeters> visitorPositions = new Dictionary<string, PositionMeters>(StringComparer.Ordinal);
        private SpaceDocument document;

        public string SessionId { get; }
        public int UndoHistoryCount { get { EnsureOwnerThread(); return history.Count; } }

        public SpaceAuthority(AssetCatalog catalog, SpaceRules rules, IMonotonicClock clock, string sessionId)
        {
            if (catalog == null || rules == null || clock == null || !ValidId(sessionId))
            {
                throw new ArgumentException("Catalog, rules, monotonic clock, and session ID are required.");
            }

            this.catalog = catalog;
            this.rules = baseRules = rules;
            this.clock = clock;
            SessionId = sessionId;
            ownerThreadId = Thread.CurrentThread.ManagedThreadId;
            document = new SpaceDocument
            {
                documentId = Guid.NewGuid().ToString("N"),
                documentEpoch = Guid.NewGuid().ToString("N"),
                templateId = "graybox",
                templateVersion = 1
            };
        }

        public SpaceDocument Snapshot()
        {
            EnsureOwnerThread();
            return document.Clone();
        }

        public CommandResult Apply(EditCommand command)
        {
            EnsureOwnerThread();
            if (command == null)
            {
                return Reject(null, "A command is required.");
            }

            if (command.type == EditCommandType.BuildPlan && (command.plan == null ||
                command.plan.edits == null || command.plan.edits.Count > StreetPlan.MaxChanges || command.plan.copySources?.Count > StreetPlan.MaxChanges ||
                command.plan.additions == null || command.plan.additions.Count > StreetPlan.MaxTiles))
                return Reject(command, "批量建造清单超出范围或缺失。");
            EditCommand request = command.Clone();
            string contextError = ValidateContext(request.sessionId, request.documentEpoch, request.clientId);
            if (request.protocolVersion != 1 || contextError != null || !ValidId(request.commandId) || !ValidId(request.entityId) ||
                (!string.IsNullOrEmpty(request.assetId) && !ValidId(request.assetId)))
            {
                return Reject(request, contextError ?? "The protocol, command ID, entity ID, or asset ID is invalid.");
            }

            string key = request.clientId + "\u001f" + request.commandId;
            if (commandResults.TryGetValue(key, out RememberedCommand remembered))
            {
                if (CommandsEqual(remembered.Request, request))
                {
                    CommandResult replay = remembered.Result.Clone();
                    replay.isReplay = true;
                    return replay;
                }

                return Reject(request, "This command ID was already used with a different payload.");
            }

            if (commandResults.Count >= MaximumRememberedCommands)
            {
                return Reject(request, "This epoch's command history is full. Save and explicitly reload before continuing.");
            }

            ClearExpiredLeases();
            CommandResult result;
            if (document.revision == long.MaxValue)
            {
                result = Reject(request, "Document revision capacity was reached. Save and explicitly reload.");
            }
            else if (request.type == EditCommandType.Workshop)
            {
                result = ApplyWorkshop(request);
            }
            else if (request.type == EditCommandType.BuildPlan)
            {
                result = ApplyPlan(request);
            }
            else if (request.type == EditCommandType.ExtendTile || request.type == EditCommandType.SetSky)
            {
                result = ApplyMapChange(request);
            }
            else if (request.type == EditCommandType.Create)
            {
                result = ApplyCreate(request);
            }
            else if (request.type == EditCommandType.Undo)
            {
                result = ApplyUndo(request);
            }
            else if (request.type == EditCommandType.SetTransform || request.type == EditCommandType.Delete)
            {
                result = ApplyExisting(request);
            }
            else
            {
                result = Reject(request, "The command type is not supported.");
            }

            commandResults.Add(key, new RememberedCommand(request, result.Clone()));
            return result;
        }

        public LeaseResult AcquireEdit(string sessionId, string documentEpoch, string clientId, string entityId)
        {
            EnsureOwnerThread();
            string contextError = ValidateContext(sessionId, documentEpoch, clientId);
            if (contextError != null)
            {
                return new LeaseResult(false, contextError);
            }

            ClearExpiredLeases();
            if (entityId == null || !entities.ContainsKey(entityId))
            {
                return new LeaseResult(false, "The object no longer exists.");
            }
            if (!string.IsNullOrEmpty(entities[entityId].craft?.owner)) return new LeaseResult(false, "请先暂停工坊再移动物件。");

            if (leases.TryGetValue(entityId, out Lease lease) && lease.ClientId != clientId)
            {
                return new LeaseResult(false, "Another participant is editing this object.");
            }

            leases[entityId] = new Lease(clientId, ReadClock() + LeaseDurationSeconds);
            return new LeaseResult(true, null);
        }

        public string ValidateTransformPreview(string sessionId, string documentEpoch, string clientId, string entityId, EntityTransform transform)
        {
            NormalizeTransformPreview(sessionId, documentEpoch, clientId, entityId, transform, out string reason);
            return reason;
        }

        public EntityTransform NormalizeTransformPreview(string sessionId, string documentEpoch, string clientId, string entityId,
            EntityTransform transform, out string reason)
        {
            EnsureOwnerThread();
            reason = ValidateContext(sessionId, documentEpoch, clientId);
            if (reason != null)
            {
                return null;
            }

            ClearExpiredLeases();
            if (entityId == null || !entities.TryGetValue(entityId, out SceneEntity entity))
            {
                reason = "The object no longer exists.";
                return null;
            }

            if (!leases.TryGetValue(entityId, out Lease lease) || lease.ClientId != clientId)
            {
                reason = "Acquire this object's edit lease before previewing a change.";
                return null;
            }

            catalog.TryGet(entity.assetId, out AssetDefinition asset);
            reason = rules.ValidateTransform(asset, transform, entities.Values, entityId);
            if (reason == null) reason = ValidateVisitorPlacement(asset, transform);
            return reason == null ? CanonicalTransform(transform) : null;
        }

        public string UpdateVisitorPose(string sessionId, string documentEpoch, string clientId, bool active, PositionMeters floorPosition)
        {
            EnsureOwnerThread();
            string error = ValidateContext(sessionId, documentEpoch, clientId);
            if (error != null) return error;
            if (!active)
            {
                if (visitorPositions.Remove(clientId)) ReleaseWorkshops(clientId);
                return null;
            }
            error = VisitorSafety.ValidateFloorPosition(floorPosition, document);
            if (error != null) return error;
            visitorPositions[clientId] = floorPosition;
            ReleaseWorkshops(clientId, floorPosition);
            return null;
        }

        public long Revision { get { EnsureOwnerThread(); return document.revision; } }

        public bool ValidateRoomEpoch(string sessionId, string documentEpoch, string clientId, out string reason)
        {
            EnsureOwnerThread();
            reason = ValidateContext(sessionId, documentEpoch, clientId);
            return reason == null;
        }

        public bool TryGetUndoTarget(string clientId, out string commandId, out string entityId, out int expectedEntityVersion, out string reason)
        {
            EnsureOwnerThread();
            commandId = null;
            entityId = null;
            expectedEntityVersion = 0;
            ClearExpiredLeases();
            if (!ValidId(clientId))
            {
                reason = "A valid participant identity is required.";
                return false;
            }

            if (history.Count == 0)
            {
                reason = "There is no committed operation to undo.";
                return false;
            }

            HistoryEntry entry = history[history.Count - 1];
            if (entry.ClientId != clientId)
            {
                reason = "The latest committed operation belongs to another participant.";
                return false;
            }

            if (leases.Count > 0)
            {
                reason = "Finish or cancel active object editing before undo.";
                return false;
            }

            if (entry.Plan != null)
            {
                if (entities.TryGetValue(entry.EntityId, out SceneEntity target)) expectedEntityVersion = target.entityVersion;
            }
            else if (entry.After == null)
            {
                if (entities.ContainsKey(entry.EntityId))
                {
                    reason = "The deleted object ID is already occupied; undo is no longer safe.";
                    return false;
                }

                expectedEntityVersion = 0;
            }
            else
            {
                if (!entities.TryGetValue(entry.EntityId, out SceneEntity current))
                {
                    reason = "The target object no longer exists; undo is no longer safe.";
                    return false;
                }

                expectedEntityVersion = current.entityVersion;
            }

            commandId = entry.CommandId;
            entityId = entry.EntityId;
            reason = null;
            return true;
        }

        public LeaseResult RenewEdit(string sessionId, string documentEpoch, string clientId, string entityId)
        {
            EnsureOwnerThread();
            string contextError = ValidateContext(sessionId, documentEpoch, clientId);
            if (contextError != null)
            {
                return new LeaseResult(false, contextError);
            }

            ClearExpiredLeases();
            if (entityId == null || !leases.TryGetValue(entityId, out Lease lease) || lease.ClientId != clientId)
            {
                return new LeaseResult(false, "Acquire an edit lease before renewing it.");
            }

            lease.ExpiresAt = ReadClock() + LeaseDurationSeconds;
            return new LeaseResult(true, null);
        }

        public LeaseResult ReleaseEdit(string sessionId, string documentEpoch, string clientId, string entityId)
        {
            EnsureOwnerThread();
            string contextError = ValidateContext(sessionId, documentEpoch, clientId);
            if (contextError != null)
            {
                return new LeaseResult(false, contextError);
            }

            ClearExpiredLeases();
            if (entityId == null || !leases.TryGetValue(entityId, out Lease lease) || lease.ClientId != clientId)
            {
                return new LeaseResult(false, "No current edit lease is owned by this participant.");
            }

            leases.Remove(entityId);
            return new LeaseResult(true, null);
        }

        public bool TryGetLeaseOwner(string entityId, out string clientId)
        {
            EnsureOwnerThread();
            ClearExpiredLeases();
            if (!string.IsNullOrEmpty(entityId) && leases.TryGetValue(entityId, out Lease lease))
            {
                clientId = lease.ClientId;
                return true;
            }

            clientId = null;
            return false;
        }

        public void Disconnect(string clientId)
        {
            EnsureOwnerThread();
            visitorPositions.Remove(clientId);
            ReleaseWorkshops(clientId);
            List<string> released = new List<string>();
            foreach (KeyValuePair<string, Lease> entry in leases)
            {
                if (entry.Value.ClientId == clientId)
                {
                    released.Add(entry.Key);
                }
            }

            foreach (string entityId in released)
            {
                leases.Remove(entityId);
            }
        }

        public void ReplaceDocument(SpaceDocument replacement)
        {
            EnsureOwnerThread();
            if (replacement == null || replacement.schemaVersion != 1 || !ValidId(replacement.documentId) ||
                !ValidId(replacement.templateId) || replacement.templateVersion < 1 ||
                !ValidId(replacement.environmentPreset) || replacement.entities == null || replacement.entities.Count > baseRules.ForDocument(replacement).EntityLimit)
            {
                throw new ArgumentException("The replacement document metadata or object count is invalid.");
            }

            SpaceDocument candidate = replacement.Clone();
            string mapError = WorldMap.Validate(candidate);
            if (mapError != null) throw new ArgumentException(mapError);
            SpaceRules candidateRules = baseRules.ForDocument(candidate);
            HashSet<string> candidateIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (SceneEntity entity in candidate.entities)
            {
                if (entity == null || !ValidId(entity.entityId) || !candidateIds.Add(entity.entityId) ||
                    (!string.IsNullOrEmpty(entity.groupId) && !ValidId(entity.groupId)) ||
                    !catalog.TryGet(entity.assetId, out AssetDefinition asset))
                {
                    throw new ArgumentException("Replacement objects must have unique IDs and known assets.");
                }

                string craftError = Workshop.Validate(entity, catalog.TryGet);
                if (craftError != null) throw new ArgumentException(craftError);
                if (entity.craft != null) entity.craft.owner = null;
                string transformError = candidateRules.ValidateTransform(asset, entity.transform, candidate.entities, entity.entityId);
                if (transformError != null)
                {
                    throw new ArgumentException(transformError);
                }

                entity.transform = CanonicalTransform(entity.transform);
                entity.entityVersion = 1;
            }

            candidate.documentEpoch = Guid.NewGuid().ToString("N");
            candidate.revision = 0;
            document = candidate;
            rules = candidateRules;
            entities.Clear();
            usedEntityIds.Clear();
            leases.Clear();
            commandResults.Clear();
            history.Clear();
            visitorPositions.Clear();
            lastBeats.Clear();
            foreach (SceneEntity entity in document.entities)
            {
                entities.Add(entity.entityId, entity);
                usedEntityIds.Add(entity.entityId);
            }
        }

        private CommandResult ApplyMapChange(EditCommand request)
        {
            if (entities.ContainsKey(request.entityId) || request.expectedEntityVersion != 0 || !string.IsNullOrEmpty(request.assetId))
                return Reject(request, "地图指令参数无效。");
            HistoryEntry entry = new HistoryEntry(request.commandId, request.clientId, request.entityId, null, null);
            if (request.type == EditCommandType.ExtendTile)
            {
                if (!WorldMap.CanExtend(document, request.tileX, request.tileZ)) return Reject(request, "请选择已铺地块的相邻空地。");
                entry.AddedTile = new WorldTile { x = request.tileX, z = request.tileZ, revision = 1 };
                document.tiles.Add(entry.AddedTile);
            }
            else
            {
                if ((request.sky != WorldMap.Day && request.sky != WorldMap.Dusk) || request.sky == document.environmentPreset)
                    return Reject(request, "天空预设无效或已启用。");
                entry.PreviousSky = document.environmentPreset;
                document.environmentPreset = request.sky;
            }
            document.revision++;
            history.Add(entry);
            if (history.Count > MaximumUndoHistory) history.RemoveAt(0);
            return Accept(request, null);
        }

        private CommandResult ApplyCreate(EditCommand request)
        {
            if (request.expectedEntityVersion != 0 || usedEntityIds.Contains(request.entityId))
            {
                return Reject(request, "Create requires an unused object ID and initial version zero.");
            }

            if (entities.Count >= rules.EntityLimit)
            {
                return Reject(request, "The editable object limit was reached.");
            }

            if (!catalog.TryGet(request.assetId, out AssetDefinition asset))
            {
                return Reject(request, "This asset is not in the current catalog.");
            }
            if (Workshop.IsProduct(request.assetId)) return Reject(request, "请在工坊完成作品，或复制已确认成品。");

            string error = rules.ValidateTransform(asset, request.transform, entities.Values, null);
            if (error == null) error = ValidateVisitorPlacement(asset, request.transform);
            if (error != null)
            {
                return Reject(request, error);
            }

            SceneEntity entity = new SceneEntity
            {
                entityId = request.entityId,
                assetId = request.assetId,
                craft = Workshop.Default(request.assetId),
                entityVersion = 1,
                transform = CanonicalTransform(request.transform)
            };
            entities.Add(entity.entityId, entity);
            usedEntityIds.Add(entity.entityId);
            document.entities.Add(entity);
            WorldMap.Touch(document, entity.transform.positionMeters);
            document.revision++;
            AddHistory(request, null, entity);
            return Accept(request, entity);
        }

        private CommandResult ApplyExisting(EditCommand request)
        {
            if (!entities.TryGetValue(request.entityId, out SceneEntity entity))
            {
                return Reject(request, "The object no longer exists.");
            }

            if (request.expectedEntityVersion != entity.entityVersion)
            {
                return Reject(request, "The object changed. Refresh from the authoritative state before editing.");
            }

            if (!leases.TryGetValue(request.entityId, out Lease lease) || lease.ClientId != request.clientId)
            {
                return Reject(request, "Acquire this object's edit lease before committing a change.");
            }

            if (!string.IsNullOrEmpty(request.assetId) && request.assetId != entity.assetId)
            {
                return RejectExistingEdit(request, "An object's asset cannot be changed by a transform or delete command.");
            }

            catalog.TryGet(entity.assetId, out AssetDefinition currentAsset);
            if (rules.HasSupportedObjects(currentAsset, entity.transform, entities.Values, entity.entityId))
            {
                return RejectExistingEdit(request, "Move or remove the objects resting on this support surface first.");
            }

            if (request.type == EditCommandType.Delete)
            {
                SceneEntity beforeDelete = entity.Clone();
                entities.Remove(entity.entityId);
                document.entities.Remove(entity);
                WorldMap.Touch(document, entity.transform.positionMeters);
                leases.Remove(entity.entityId);
                document.revision++;
                AddHistory(request, beforeDelete, null);
                return Accept(request, null);
            }

            if (entity.entityVersion == int.MaxValue)
            {
                return RejectExistingEdit(request, "Object version capacity was reached. Save and explicitly reload.");
            }

            catalog.TryGet(entity.assetId, out AssetDefinition asset);
            string error = rules.ValidateTransform(asset, request.transform, entities.Values, entity.entityId);
            if (error == null) error = ValidateVisitorPlacement(asset, request.transform);
            if (error != null)
            {
                return RejectExistingEdit(request, error);
            }

            SceneEntity beforeTransform = entity.Clone();
            entity.transform = CanonicalTransform(request.transform);
            Workshop.MoveDisplay(beforeTransform, entity);
            entity.entityVersion++;
            document.revision++;
            leases.Remove(entity.entityId);
            TouchMove(beforeTransform.transform.positionMeters, entity.transform.positionMeters);
            AddHistory(request, beforeTransform, entity);
            return Accept(request, entity);
        }

        private CommandResult RejectExistingEdit(EditCommand request, string reason)
        {
            leases.Remove(request.entityId);
            return Reject(request, reason);
        }

        private CommandResult ApplyUndo(EditCommand request)
        {
            if (!ValidId(request.undoTargetCommandId) || history.Count == 0)
            {
                return Reject(request, "The latest undo target is missing or the history is empty.");
            }

            HistoryEntry entry = history[history.Count - 1];
            if (entry.CommandId != request.undoTargetCommandId || entry.ClientId != request.clientId || entry.EntityId != request.entityId)
            {
                return Reject(request, entry.ClientId != request.clientId
                    ? "The latest committed operation belongs to another participant."
                    : "Undo is only allowed for the latest committed operation.");
            }

            ClearExpiredLeases();
            if (leases.Count > 0)
            {
                return Reject(request, "Finish or cancel active object editing before undo.");
            }

            if (document.revision == long.MaxValue)
            {
                return Reject(request, "Document revision capacity was reached. Save and explicitly reload.");
            }

            SceneEntity current = null;
            entities.TryGetValue(entry.EntityId, out current);
            int currentVersion = current == null ? 0 : current.entityVersion;
            if (request.expectedEntityVersion != currentVersion)
            {
                return Reject(request, "The object changed after that operation; refresh before undo.");
            }

            if (entry.Plan != null) return UndoPlan(request, entry.Plan);
            if (!string.IsNullOrEmpty(current?.craft?.owner)) return Reject(request, "请先暂停工坊。");
            if (entry.AddedTile != null || entry.PreviousSky != null)
            {
                if (entry.AddedTile != null)
                {
                    foreach (PositionMeters feet in visitorPositions.Values)
                        if (Math.Abs(feet.x - WorldMap.Center(entry.AddedTile.x)) < WorldMap.HalfTile + VisitorSafety.BodyRadiusMeters &&
                            Math.Abs(feet.z - WorldMap.Center(entry.AddedTile.z)) < WorldMap.HalfTile + VisitorSafety.BodyRadiusMeters)
                            return Reject(request, "请先离开准备撤销的地块。");
                    WorldTile tile = document.Tile(entry.AddedTile.x, entry.AddedTile.z);
                    if (tile == null || !document.tiles.Remove(tile)) return Reject(request, "地块已变化，请刷新后重试。");
                }
                else document.environmentPreset = entry.PreviousSky;
                document.revision++;
                history.RemoveAt(history.Count - 1);
                return Accept(request, null);
            }

            if (entry.Before == null)
            {
                if (current == null || request.expectedEntityVersion < 1)
                {
                    return Reject(request, "The created object no longer exists; undo is no longer safe.");
                }

                entities.Remove(entry.EntityId);
                document.entities.Remove(current);
                WorldMap.Touch(document, current.transform.positionMeters);
                leases.Remove(entry.EntityId);
                document.revision++;
                history.RemoveAt(history.Count - 1);
                return Accept(request, null);
            }

            if (entry.After == null)
            {
                if (current != null || entities.Count >= rules.EntityLimit || usedEntityIds.Contains(entry.EntityId) == false ||
                    entry.Before.entityVersion == int.MaxValue)
                {
                    return Reject(request, "The deleted object cannot be safely restored in the current document.");
                }

                if (!catalog.TryGet(entry.Before.assetId, out AssetDefinition restoredAsset))
                    return Reject(request, "The deleted asset is no longer available.");
                string restoreError = rules.ValidateTransform(restoredAsset, entry.Before.transform, entities.Values, entry.EntityId);
                if (restoreError == null) restoreError = ValidateVisitorPlacement(restoredAsset, entry.Before.transform);
                if (restoreError != null) return Reject(request, restoreError);
                SceneEntity restored = entry.Before.Clone();
                restored.entityVersion = entry.Before.entityVersion + 1;
                entities.Add(restored.entityId, restored);
                document.entities.Add(restored);
                WorldMap.Touch(document, restored.transform.positionMeters);
                document.revision++;
                history.RemoveAt(history.Count - 1);
                return Accept(request, restored);
            }

            if (current == null || current.entityVersion == int.MaxValue || !catalog.TryGet(entry.Before.assetId, out AssetDefinition asset))
            {
                return Reject(request, "The transformed object cannot be safely restored.");
            }

            if (rules.HasSupportedObjects(asset, current.transform, entities.Values, entry.EntityId))
            {
                return Reject(request, "Undo the objects resting on this support surface before restoring its previous pose.");
            }

            string error = rules.ValidateTransform(asset, entry.Before.transform, entities.Values, entry.EntityId);
            if (error == null) error = ValidateVisitorPlacement(asset, entry.Before.transform);
            if (error != null) return Reject(request, error);
            TouchMove(current.transform.positionMeters, entry.Before.transform.positionMeters);
            current.transform = entry.Before.transform.Clone();
            current.craft = entry.Before.craft?.Clone();
            current.entityVersion++;
            document.revision++;
            leases.Remove(entry.EntityId);
            history.RemoveAt(history.Count - 1);
            return Accept(request, current);
        }

        private void TouchMove(PositionMeters before, PositionMeters after)
        {
            if (!WorldMap.IsOpen(document)) return;
            WorldMap.Touch(document, before);
            if (WorldMap.Key(before) != WorldMap.Key(after)) WorldMap.Touch(document, after);
        }

        private string ValidateVisitorPlacement(AssetDefinition asset, EntityTransform transform)
        {
            foreach (PositionMeters position in visitorPositions.Values)
            {
                string error = VisitorSafety.ValidatePlacement(catalog, entities.Values, asset, transform, position, document);
                if (error != null) return error;
            }
            return null;
        }

        private void AddHistory(EditCommand command, SceneEntity before, SceneEntity after)
        {
            history.Add(new HistoryEntry(command.commandId, command.clientId, command.entityId,
                before == null ? null : before.Clone(), after == null ? null : after.Clone()));
            if (history.Count > MaximumUndoHistory) history.RemoveAt(0);
        }

        private string ValidateContext(string sessionId, string documentEpoch, string clientId)
        {
            if (sessionId != SessionId)
            {
                return "The room session changed. Rejoin the current host.";
            }

            if (documentEpoch != document.documentEpoch)
            {
                return "The work was loaded or reset. Request the current snapshot.";
            }

            return ValidId(clientId) ? null : "A valid participant identity is required.";
        }

        private void ClearExpiredLeases()
        {
            double now = ReadClock();
            List<string> expired = new List<string>();
            foreach (KeyValuePair<string, Lease> entry in leases)
            {
                if (entry.Value.ExpiresAt <= now)
                {
                    expired.Add(entry.Key);
                }
            }

            foreach (string entityId in expired)
            {
                leases.Remove(entityId);
            }
        }

        private double ReadClock()
        {
            double now = clock.Seconds;
            if (double.IsNaN(now) || double.IsInfinity(now))
            {
                throw new InvalidOperationException("The monotonic clock must provide finite time.");
            }

            return now;
        }

        private CommandResult Accept(EditCommand command, SceneEntity entity)
        {
            return new CommandResult
            {
                commandId = command.commandId,
                documentEpoch = document.documentEpoch,
                accepted = true,
                revision = document.revision,
                entity = entity == null ? null : entity.Clone()
            };
        }

        private CommandResult Reject(EditCommand command, string reason)
        {
            return new CommandResult
            {
                commandId = command == null ? null : command.commandId,
                documentEpoch = document.documentEpoch,
                accepted = false,
                reason = reason,
                revision = document.revision
            };
        }

        private static EntityTransform CanonicalTransform(EntityTransform transform)
        {
            EntityTransform normalized = transform.Clone();
            normalized.positionMeters = new PositionMeters(transform.positionMeters.x, transform.positionMeters.y, transform.positionMeters.z);
            normalized.yawDegrees %= 360f;
            if (normalized.yawDegrees < 0f)
            {
                normalized.yawDegrees += 360f;
            }

            if (normalized.yawDegrees >= 360f)
            {
                normalized.yawDegrees = 0f;
            }

            return normalized;
        }

        private static bool CommandsEqual(EditCommand first, EditCommand second)
        {
            return first.protocolVersion == second.protocolVersion && first.sessionId == second.sessionId &&
                first.documentEpoch == second.documentEpoch && first.clientId == second.clientId &&
                first.commandId == second.commandId && first.type == second.type && first.entityId == second.entityId &&
                first.assetId == second.assetId && first.undoTargetCommandId == second.undoTargetCommandId &&
                first.expectedEntityVersion == second.expectedEntityVersion &&
                first.tileX == second.tileX && first.tileZ == second.tileZ && first.sky == second.sky &&
                first.craftAction == second.craftAction && first.craftValue == second.craftValue && first.craftText == second.craftText &&
                first.craftPoint.Equals(second.craftPoint) &&
                TransformsEqual(first.transform, second.transform) && PlansEqual(first.plan, second.plan);
        }

        private static bool TransformsEqual(EntityTransform first, EntityTransform second)
        {
            if (first == null || second == null)
            {
                return first == second;
            }

            return first.positionMeters.x.Equals(second.positionMeters.x) && first.positionMeters.y.Equals(second.positionMeters.y) &&
                first.positionMeters.z.Equals(second.positionMeters.z) && first.yawDegrees.Equals(second.yawDegrees) &&
                first.uniformScale.Equals(second.uniformScale) && first.roadLength.Equals(second.roadLength);
        }

        private static bool ValidId(string value)
        {
            if (string.IsNullOrWhiteSpace(value) || value.Length > 128)
            {
                return false;
            }

            foreach (char character in value)
            {
                if (char.IsControl(character))
                {
                    return false;
                }
            }

            return true;
        }

        private void EnsureOwnerThread()
        {
            if (Thread.CurrentThread.ManagedThreadId != ownerThreadId)
            {
                throw new InvalidOperationException("Process authority operations on their owning main thread.");
            }
        }

        private sealed class Lease
        {
            public string ClientId { get; }
            public double ExpiresAt { get; set; }

            public Lease(string clientId, double expiresAt)
            {
                ClientId = clientId;
                ExpiresAt = expiresAt;
            }
        }

        private sealed class RememberedCommand
        {
            public EditCommand Request { get; }
            public CommandResult Result { get; }

            public RememberedCommand(EditCommand request, CommandResult result)
            {
                Request = request;
                Result = result;
            }
        }

        private sealed class HistoryEntry
        {
            public string CommandId { get; }
            public string ClientId { get; }
            public string EntityId { get; }
            public SceneEntity Before { get; }
            public SceneEntity After { get; }
            public WorldTile AddedTile;
            public string PreviousSky;
            public PlanHistory Plan;

            public HistoryEntry(string commandId, string clientId, string entityId, SceneEntity before, SceneEntity after)
            {
                CommandId = commandId;
                ClientId = clientId;
                EntityId = entityId;
                Before = before;
                After = after;
            }
        }
    }
}
