using System.Text.Json.Nodes;

namespace RecotteStudio.Core;

/// <summary>Static camera position and look-at point in Recotte model coordinates.</summary>
public sealed record CharacterCamera(IReadOnlyList<decimal> Position, IReadOnlyList<decimal> LookAt);

/// <summary>Replaces one or both camera vectors on a supported 3D character clip.</summary>
public sealed record SetCharacterCameraOperation(TimelineObjectReference Target, IReadOnlyList<decimal>? Position = null,
    IReadOnlyList<decimal>? LookAt = null) : ProjectOperation
{
    /// <inheritdoc/>
    public override ProjectOperationKind Kind => ProjectOperationKind.SetCharacterCamera;
}

/// <summary>Restores the layer's camera position and target to one clip.</summary>
public sealed record ResetCharacterCameraOperation(TimelineObjectReference Target) : ProjectOperation
{
    /// <inheritdoc/>
    public override ProjectOperationKind Kind => ProjectOperationKind.ResetCharacterCamera;
}

public sealed partial class ProjectEditor
{
    internal static string CharacterModelType(JsonObject root, JsonObject layer)
    {
        string? key = JsonAccess.GetPropertyString(layer, "Speaker");
        if (key is null || root["speakers"] is not JsonArray speakers) return "unknown";
        var matches = speakers.OfType<JsonObject>().Where(s =>
            JsonAccess.TryGetString(s, "key", out string registered) && registered == key).Take(2).ToArray();
        return matches.Length == 1 && JsonAccess.TryGetString(matches[0], "file", out string file)
            ? CharacterModelCatalog.Identify(key, file) : "unknown";
    }

    private static decimal[]? ReadVector(JsonNode? value)
    {
        if (value is not JsonArray { Count: 3 } a) return null;
        decimal[] vector = new decimal[3];
        for (int i = 0; i < vector.Length; i++)
            if (!JsonAccess.TryGetDecimal(a[i], out vector[i])) return null;
        return vector;
    }

    internal static CharacterCamera? ReadCamera(JsonObject owner)
    {
        if (owner["properties"] is not JsonObject properties || properties["Camera"] is not JsonObject entry ||
            !JsonAccess.TryGetInt32(entry, "p-type", out int type) || type != 12 ||
            !JsonAccess.TryGetInt32(entry, "p-subtype", out int subtype) || subtype != 0 ||
            !JsonNode.DeepEquals(entry["p-cig"], JsonValue.Create(false)) ||
            entry["keyframes"] is not JsonArray { Count: 0 } || entry["p-value"] is not JsonObject camera ||
            ReadVector(camera["up"]) is not [0, 1, 0] ||
            ReadVector(camera["pos"]) is not decimal[] pos || ReadVector(camera["tar"]) is not decimal[] target)
            return null;
        return new(pos, target);
    }

    private EditResult EditCamera(TimelineObjectId id, IReadOnlyList<decimal>? position, IReadOnlyList<decimal>? lookAt, bool reset)
    {
        var found = Find(id);
        if (found is null) return EditResult.Failed("RC4201", "The target timeline object does not exist.");
        var (layer, obj, _, path) = found.Value;
        if (IsTimelineLocked(layer, obj)) return EditResult.Failed("RC4207", "The target object or layer is locked.", path);
        if (!IsStandingCharacter(layer, obj) || CharacterModelType(root, layer) != "3D")
            return EditResult.Failed("RC4955", "Camera editing requires a Speaker Character identified as 3D in the model catalog.", path);
        if (ReadCamera(obj) is not CharacterCamera current)
            return EditResult.Failed("RC4955", "The clip requires a supported static camera.", path);
        if (reset)
        {
            if (ReadCamera(layer) is not CharacterCamera defaults)
                return EditResult.Failed("RC4955", "The layer camera default is unavailable.", path);
            position = defaults.Position;
            lookAt = defaults.LookAt;
        }
        if (position is null && lookAt is null)
            return EditResult.Failed("RC4956", "Provide position or lookAt.", path);
        var pos = position ?? current.Position;
        var tar = lookAt ?? current.LookAt;
        if (pos.Count != 3 || tar.Count != 3 || pos[0] == tar[0] && pos[2] == tar[2])
            return EditResult.Failed("RC4956", "Use two XYZ points with a viewing direction independent of the up axis.", path);
        JsonObject camera = (JsonObject)obj["properties"]!["Camera"]!["p-value"]!;
        string before = camera.ToJsonString();
        if (position is not null) camera["pos"] = new JsonArray(pos[0], pos[1], pos[2]);
        if (lookAt is not null) camera["tar"] = new JsonArray(tar[0], tar[1], tar[2]);
        ProjectChange change = new(reset ? "ResetCharacterCamera" : "SetCharacterCamera", id.ToString(),
            before, camera.ToJsonString(), path + ".properties.Camera.p-value");
        changes.Add(change);
        return EditResult.Succeeded(new[] { change });
    }
}
