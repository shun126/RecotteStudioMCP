using System.Text.Json.Nodes;

namespace RecotteStudio.Core;

/// <summary>
/// Requests that a Speaker Character be cut at each of At, in project seconds, so that each part can be placed, sized,
/// and turned on its own, as in shots cut from one scene.
/// </summary>
public sealed record SplitSpeakerCharacterRequest(TimelineObjectId ObjectId, IReadOnlyList<ProjectTime> At);

/// <summary>
/// Contains the outcome of splitting a Speaker Character: the parts after the first, in time order. The first part keeps
/// the original object key.
/// </summary>
public sealed record SpeakerCharacterSplitResult(EditResult EditResult, IReadOnlyList<TimelineObjectId> CreatedObjectIds)
{
    /// <summary>Gets whether the split succeeded.</summary>
    public bool Success => EditResult.Success;
}

/// <summary>
/// Cuts a Speaker Character at each of At, in project seconds; the original keeps the first part and each later part
/// becomes a new Speaker Character on the same layer.
/// </summary>
public sealed record SplitSpeakerCharacterOperation(TimelineObjectReference Target, IReadOnlyList<ProjectTime> At) : ProjectOperation
{
    /// <summary>Gets the stable machine-readable operation kind.</summary>
    public override ProjectOperationKind Kind => ProjectOperationKind.SplitSpeakerCharacter;
}

public sealed partial class ProjectEditor
{
    /// <summary>
    /// Cuts a Speaker Character at each requested time. The original object keeps the first part and its object key; each
    /// later part is a copy of it with a new object key, inserted right after it on the same layer, so every part starts
    /// with the same position, size, angle, flip, camera, and default action and can be changed alone afterwards. The
    /// parts cover exactly the original time range, so the voices and actions on the layer are not moved.
    /// Each clip effect goes to the part that holds it whole, keeping its place in time; an out-effect aligned with the
    /// end, such as Alpha Fade Out, goes to the last part and stays aligned with its end. Nothing changes when a time is
    /// outside the clip or out of order, a part would be shorter than one frame, a property or effect is animated with
    /// keyframes, an effect would be cut in two, another object is joined to the character, or it is locked.
    /// </summary>
    public SpeakerCharacterSplitResult SplitSpeakerCharacter(SplitSpeakerCharacterRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.At);
        var found = Find(request.ObjectId);
        if (found is null) return SplitFailed("RC4201", "The target timeline object does not exist.");
        (JsonObject layer, JsonObject obj, int objectIndex, string path) = found.Value;
        if (!IsSpeakerCharacter(layer, obj))
            return SplitFailed("RC4951", "Only a Speaker Character, the character a Speaker layer shows, can be split.", path);
        if (IsTimelineLocked(layer, obj)) return SplitFailed("RC4207", "The target object or layer is locked.", path);
        if (!TryGetTimeRange(obj, out decimal start, out decimal end) || start >= end)
            return SplitFailed("RC4951", "The Speaker Character has no valid time range.", path);
        if (JoiningObject(layer, obj, start, end) is int joined)
            return SplitFailed("RC4303", $"The object with key {joined} on the same layer is joined to the character, and splitting it would leave that object out of place. Remove that object first, or split the character in Recotte Studio.", path);

        decimal[] cuts = request.At.Select(time => time.TotalSeconds).ToArray();
        string? timeError = CheckSplitTimes(cuts, start, end, FrameLength());
        if (timeError is not null) return SplitFailed("RC4952", timeError, path);
        if (AnimatedProperty(obj) is string animated)
            return SplitFailed("RC4953", $"The {animated} of the character is animated with keyframes, whose times cannot be divided between the parts; remove the keyframes or split the character in Recotte Studio.", $"{path}.properties.{animated}");

        // Part boundaries relative to the clip start, as effect start times are.
        decimal[] edges = cuts.Select(cut => cut - start).Prepend(0m).Append(end - start).ToArray();
        int partCount = edges.Length - 1;
        List<JsonObject>[] partEffects = Enumerable.Range(0, partCount).Select(_ => new List<JsonObject>()).ToArray();
        if (obj["sub-objects"] is JsonArray effects)
        {
            for (int index = 0; index < effects.Count; index++)
            {
                string effectPath = $"{path}.sub-objects[{index}]";
                if (effects[index] is not JsonObject effect || !IsClipEffect(effect) ||
                    !JsonAccess.TryGetString(effect, "category", out string category) ||
                    category is not ("InEffect" or "OutEffect") && !IsSupportedClipEffect(effect) ||
                    !JsonAccess.TryGetDecimal(effect, "start-time", out decimal offset) || offset < 0 ||
                    !JsonAccess.TryGetDecimal(effect, "duration", out decimal duration) || duration <= 0)
                    return SplitFailed("RC4954", "The character has an effect whose timing cannot be divided between the parts; remove it first, or split the character in Recotte Studio.", effectPath);
                string name = JsonAccess.TryGetString(effect, "type-name", out string key) && key.Length > 0 ? key : category;
                if (effect["properties"] is JsonObject effectProperties &&
                    effectProperties.Any(item => item.Value is JsonObject property && HasKeyframes(property)))
                    return SplitFailed("RC4953", $"The effect '{name}' is animated with keyframes, whose times cannot be divided between the parts.", effectPath);

                decimal length = edges[^1];
                bool followsEnd = category == "OutEffect" && Math.Abs(offset - (length - duration)) <= 0.000001m;
                int part;
                decimal partOffset;
                if (followsEnd)
                {
                    part = partCount - 1;
                    partOffset = edges[part + 1] - edges[part] - duration;
                    if (partOffset < 0)
                        return SplitFailed("RC4954", $"The effect '{name}' lasts {duration} seconds, longer than the last part. Split later, or shorten the effect first.", effectPath);
                }
                else
                {
                    part = Enumerable.Range(0, partCount).FirstOrDefault(
                        candidate => edges[candidate] <= offset && offset + duration <= edges[candidate + 1], -1);
                    if (part < 0)
                        return SplitFailed("RC4954", FormattableString.Invariant(
                            $"The effect '{name}' runs from {start + offset} to {start + offset + duration} seconds, across a split time. Split outside it, or move or remove the effect first."), effectPath);
                    partOffset = offset - edges[part];
                }
                JsonObject placed = (JsonObject)effect.DeepClone();
                placed["start-time"] = partOffset;
                partEffects[part].Add(placed);
            }
        }
        else if (obj.ContainsKey("sub-objects"))
            return SplitFailed("RC4954", "The character has no valid sub-objects array.", $"{path}.sub-objects");

        // Every new part needs its own key before anything changes, so a failed allocation leaves the project as it was.
        HashSet<int> keys = AllObjectKeys().ToHashSet();
        int[] newKeys = new int[partCount - 1];
        for (int index = 0; index < newKeys.Length; index++)
        {
            try { newKeys[index] = allocator.Allocate(keys); }
            catch (Exception exception) when (exception is OverflowException or InvalidOperationException)
            { return SplitFailed("RC4955", exception.Message, path); }
            if (!keys.Add(newKeys[index])) return SplitFailed("RC4955", "The object-key allocator returned a key already in use.", path);
        }

        JsonObject original = (JsonObject)obj.DeepClone();
        JsonArray objects = (JsonArray)layer["layer-objects"]!;
        string target = request.ObjectId.ToString();
        List<ProjectChange> made = new();
        bool snapsToEnd = obj["snap-to-end"] is JsonValue snap && snap.TryGetValue(out bool snapped) && snapped;

        Change(obj, "end-time", cuts[0], "SplitSpeakerCharacter", target, $"{path}.end-time", made);
        // Only the last part still ends where the original did, so only it keeps an end snap.
        if (snapsToEnd) Change(obj, "snap-to-end", false, "SplitSpeakerCharacter", target, $"{path}.snap-to-end", made);
        if (obj["sub-objects"] is JsonArray originalEffects)
        {
            JsonArray kept = new(partEffects[0].Select(effect => (JsonNode)effect).ToArray());
            if (kept.ToJsonString() != originalEffects.ToJsonString())
            {
                ProjectChange change = new("SplitSpeakerCharacter", target, originalEffects.ToJsonString(), kept.ToJsonString(), $"{path}.sub-objects");
                obj["sub-objects"] = kept;
                changes.Add(change);
                made.Add(change);
            }
        }

        List<TimelineObjectId> created = new();
        for (int part = 1; part < partCount; part++)
        {
            JsonObject piece = (JsonObject)original.DeepClone();
            decimal partStart = cuts[part - 1], partEnd = part < cuts.Length ? cuts[part] : end;
            piece["objkey"] = newKeys[part - 1];
            piece["start-time"] = partStart;
            piece["end-time"] = partEnd;
            piece["selected"] = false;
            // The part starts where the cut is, not where anything the original snapped to put it.
            if (piece.ContainsKey("start-snap")) piece["start-snap"] = 0;
            if (piece.ContainsKey("snap-to-end")) piece["snap-to-end"] = snapsToEnd && part == partCount - 1;
            if (piece.ContainsKey("sub-objects")) piece["sub-objects"] = new JsonArray(partEffects[part].Select(effect => (JsonNode)effect).ToArray());
            int insertAt = objectIndex + part;
            objects.Insert(insertAt, piece);
            TimelineObjectId id = new(request.ObjectId.LayerIndex, newKeys[part - 1]);
            created.Add(id);
            ProjectChange change = new("SplitSpeakerCharacter", id.ToString(), null,
                FormattableString.Invariant($"{partStart}-{partEnd}"), $"$.layers[{request.ObjectId.LayerIndex}].layer-objects[{insertAt}]");
            changes.Add(change);
            made.Add(change);
        }
        return new(EditResult.Succeeded(made), created);
    }

    /// <summary>Returns whether SplitSpeakerCharacter accepts the object: an unlocked Speaker Character without keyframes or a joined object.</summary>
    internal static bool CanSplitSpeakerCharacter(JsonObject layer, JsonObject obj) => IsSpeakerCharacter(layer, obj) &&
        !IsTimelineLocked(layer, obj) && TryGetTimeRange(obj, out decimal start, out decimal end) && start < end &&
        JoiningObject(layer, obj, start, end) is null && AnimatedProperty(obj) is null;

    // The character a Speaker layer shows.
    private static bool IsSpeakerCharacter(JsonObject layer, JsonObject obj) =>
        JsonAccess.TryGetString(layer, "type", out string layerType) && layerType == "Speaker" &&
        JsonAccess.TryGetString(obj, "type", out string objectType) && objectType == "Speaker Character";

    // Keyframe times belong to the whole clip, so a property animated with them cannot be divided between parts.
    private static string? AnimatedProperty(JsonObject obj) => obj["properties"] is JsonObject properties
        ? properties.Where(item => item.Value is JsonObject property && HasKeyframes(property)).Select(item => item.Key).FirstOrDefault()
        : null;

    /// <summary>Checks that every split time lies inside the clip in ascending order and leaves each part at least one frame long.</summary>
    private static string? CheckSplitTimes(IReadOnlyList<decimal> cuts, decimal start, decimal end, decimal? frame)
    {
        if (cuts.Count == 0) return "At least one split time is required.";
        decimal minimum = frame ?? 0m;
        decimal previous = start;
        foreach (decimal cut in cuts)
        {
            if (cut <= start || cut >= end)
                return FormattableString.Invariant($"The split time {cut} must lie inside the character's time range, after {start} and before {end} seconds.");
            if (cut <= previous)
                return "The split times must be in ascending order without repeats.";
            if (cut - previous < minimum)
                return FormattableString.Invariant($"The split time {cut} leaves a part shorter than one frame ({minimum:0.######} seconds).");
            previous = cut;
        }
        return end - previous < minimum
            ? FormattableString.Invariant($"The last part, from {previous} to {end} seconds, is shorter than one frame ({minimum:0.######} seconds).")
            : null;
    }

    // One frame at the project frame rate, or null when the rate is unknown.
    private decimal? FrameLength() => root["setting"] is JsonObject setting && JsonAccess.TryGetDecimal(setting, "fps", out decimal fps) && fps > 0
        ? 1m / fps : null;

    private static SpeakerCharacterSplitResult SplitFailed(string code, string message, string? path = null) =>
        new(EditResult.Failed(code, message, path), Array.Empty<TimelineObjectId>());
}
