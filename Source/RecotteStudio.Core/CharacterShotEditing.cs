using System.Text.Json.Nodes;

namespace RecotteStudio.Core;

/// <summary>Splits a standing-character clip at an absolute timeline time.</summary>
public sealed record SplitTimelineObjectOperation(TimelineObjectReference Target, ProjectTime Time) : ProjectOperation
{
    /// <inheritdoc/>
    public override ProjectOperationKind Kind => ProjectOperationKind.SplitTimelineObject;
}

/// <summary>Copies a standing-character clip into an unoccupied interval.</summary>
public sealed record DuplicateTimelineObjectOperation(TimelineObjectReference Target, ProjectTime Start, ProjectTime End) : ProjectOperation
{
    /// <inheritdoc/>
    public override ProjectOperationKind Kind => ProjectOperationKind.DuplicateTimelineObject;
}

public sealed partial class ProjectEditor
{
    internal static bool IsStandingCharacter(JsonObject layer, JsonObject obj) =>
        JsonAccess.TryGetString(layer, "type", out string lt) && lt == "Speaker" &&
        JsonAccess.TryGetString(obj, "type", out string ot) && ot == "Speaker Character";

    internal static bool CanCopyCharacter(JsonObject layer, JsonObject obj) =>
        IsStandingCharacter(layer, obj) && CanMoveClip(layer, obj) && TryGetBounds(obj, out ObjectBounds bounds) &&
        bounds.Width > 0 && bounds.Height > 0 &&
        obj["sub-objects"] is JsonArray { Count: 0 } &&
        obj["properties"] is JsonObject properties && properties.All(p => p.Value is JsonObject entry &&
            entry["keyframes"] is JsonArray { Count: 0 }) &&
        JsonNode.DeepEquals(obj["fkft"], JsonValue.Create(false)) &&
        JsonNode.DeepEquals(obj["snap-to-end"], JsonValue.Create(false)) &&
        JsonAccess.TryGetInt32(obj, "start-snap", out int snap) && snap == 0;

    private static bool OverlapsCharacter(JsonObject layer, JsonObject? except, decimal start, decimal end) =>
        ((JsonArray)layer["layer-objects"]!).OfType<JsonObject>().Any(other =>
            !ReferenceEquals(other, except) && IsStandingCharacter(layer, other) &&
            (!TryGetTimeRange(other, out decimal s, out decimal e) || s < end && start < e));

    private OperationExecutionResult CopyCharacter(TimelineObjectId id, decimal start, decimal? duplicateEnd)
    {
        var found = Find(id);
        OperationExecutionResult Fail(string code, string message) => new(EditResult.Failed(code, message, found?.path), id.ToString());
        if (found is null) return Fail("RC4201", "Character clip not found.");
        var (layer, obj, index, path) = found.Value;
        if (IsTimelineLocked(layer, obj)) return Fail("RC4207", "The target object or layer is locked.");
        if (!CanCopyCharacter(layer, obj) || !TryGetTimeRange(obj, out decimal oldStart, out decimal oldEnd))
            return Fail("RC4951", "Select an unjoined Speaker Character without effects, snap dependencies or keyframes.");
        bool split = duplicateEnd is null;
        decimal end = duplicateEnd ?? oldEnd;
        if (start < 0 || start >= end || split && start <= oldStart)
            return Fail("RC4952", "Choose a positive interval, or a split time strictly inside the clip.");
        if (!split && OverlapsCharacter(layer, null, start, end))
            return Fail("RC4953", "The interval overlaps another standing character on the same layer.");

        int key;
        var existingKeys = AllObjectKeys();
        try { key = allocator.Allocate(existingKeys); }
        catch (Exception e) when (e is OverflowException or InvalidOperationException) { return Fail("RC4954", e.Message); }
        if (existingKeys.Contains(key)) return Fail("RC4954", "The allocated object key is already in use.");
        EditResult? durationError = ApplyDuration(end);
        if (durationError is not null) return new(durationError, id.ToString());
        JsonObject copy = (JsonObject)obj.DeepClone();
        copy["objkey"] = key;
        copy["selected"] = false;
        copy["start-time"] = start;
        copy["end-time"] = end;
        string operation = split ? "SplitTimelineObject" : "DuplicateTimelineObject";
        List<ProjectChange> made = new();
        if (split) Change(obj, "end-time", start, operation, id.ToString(), path + ".end-time", made);
        JsonArray objects = (JsonArray)layer["layer-objects"]!;
        int insertion = split ? index + 1 : objects.Count;
        objects.Insert(insertion, copy);
        TimelineObjectId created = new(id.LayerIndex, key);
        ProjectChange addition = new(operation, created.ToString(), null, copy.ToJsonString(),
            $"$.layers[{id.LayerIndex}].layer-objects[{insertion}]");
        changes.Add(addition);
        made.Add(addition);
        return new(EditResult.Succeeded(made), id.ToString(), created);
    }
}
