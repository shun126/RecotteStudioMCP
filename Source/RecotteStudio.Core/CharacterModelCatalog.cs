using System.Text.Json;
using System.Text.Json.Nodes;

namespace RecotteStudio.Core;

// Use the model metadata published by the pack. The bundled snapshot also supports offline project editing.
internal static class CharacterModelCatalog
{
    private sealed record Model(string Key, string Type);
    private static readonly Lazy<Dictionary<string, Model?>> Models = new(Load);

    internal static string Identify(string? key, string? file)
    {
        if (key is null || file is null) return "unknown";
        string path = file.Replace('\\', '/');
        int separator = path.LastIndexOf('/');
        if (separator < 0 || !path[..separator].EndsWith("/RecotteStudio/models", StringComparison.OrdinalIgnoreCase))
            return "unknown";
        return Models.Value.TryGetValue(path[(separator + 1)..], out Model? model) && model?.Key == key
            ? model.Type : "unknown";
    }

    private static Dictionary<string, Model?> Load()
    {
        // File, registry key and dimension from info.json (v1) or contents-info (v2).
        Dictionary<string, Model?> models = new(StringComparer.OrdinalIgnoreCase)
        {
            ["2d-chifuyu.rsp"] = new("2d-chifuyu", "2D"),
            ["2D-frimomen-ikeoji.rsp"] = new("2d-frimomen-ikeoji", "2D"),
            ["2D-frimomen.rsp"] = new("frimomen", "2D"),
            ["2D-Itako.rsp"] = new("2D-Itako", "2D"),
            ["2D-karin.rsp"] = new("2Dkarin", "2D"),
            ["2D-Kiritan.rsp"] = new("2D-Kiritan", "2D"),
            ["2D-Maki.rsp"] = new("2D-Maki", "2D"),
            ["2D-Maki_seihuku.rsp"] = new("maki_seihuku", "2D"),
            ["2D-Maki_shihuku.rsp"] = new("maki_shihuku", "2D"),
            ["2D-mary.rsp"] = new("2D-mary", "2D"),
            ["2D-Rikka.rsp"] = new("2Drikka", "2D"),
            ["2D-ririse.rsp"] = new("2D-彩澄りりせ", "2D"),
            ["2D-ririse_seihuku.rsp"] = new("2d-ririse_seihuku", "2D"),
            ["2D-shuo-seihuku.rsp"] = new("2d-shuo-seihuku", "2D"),
            ["2D-shuo.rsp"] = new("2D-彩澄しゅお", "2D"),
            ["2d-sora-seihuku.rsp"] = new("2d-sora-seihuku", "2D"),
            ["2D-suite_man.rsp"] = new("2D-スーツ男性", "2D"),
            ["2D-suite_man_mask.rsp"] = new("2D-スーツ男性(マスクver)", "2D"),
            ["2D-suite_woman.rsp"] = new("2D-スーツ女性", "2D"),
            ["2D-suite_woman_mask.rsp"] = new("2D-スーツ女性(マスクver)", "2D"),
            ["2D-TsuinaChan.rsp"] = new("2D-TsuinaChan", "2D"),
            ["2D-TsuinaChan_seihuku.rsp"] = new("2D-ついなちゃん(制服)", "2D"),
            ["2D-working_cat.rsp"] = new("2D-仕事猫", "2D"),
            ["2D-Zunko.rsp"] = new("2D-Zunko", "2D"),
            ["hanakuma_chifuyu.rsp"] = new("hanakuma_chifuyu", "3D"),
            ["haruno_sora.rsp"] = new("haruno_sora", "3D"),
            ["hiyama_kiyoteru_rs.rsp"] = new("hiyama_kiyoteru_rs", "3D"),
            ["kaai_yuki.rsp"] = new("kaai_yuki", "3D"),
            ["kizuna_akari.rsp"] = new("kizuna_akari", "3D"),
            ["koharu_rikka.rsp"] = new("koharu_rikka", "3D"),
            ["konomi_mai.rsp"] = new("konomi_mai", "3D"),
            ["konomi_mai_rs.rsp"] = new("konomi_mai_rs", "3D"),
            ["kotonoha_akane.rsp"] = new("kotonoha_akane", "3D"),
            ["kotonoha_aoi.rsp"] = new("kotonoha_aoi", "3D"),
            ["natsuki_karin.rsp"] = new("natsuki_karin", "3D"),
            ["SD-Sora.rsp"] = new("SD-Sora", "2D"),
            ["tohoku_zunko.rsp"] = new("tohoku_zunko", "3D"),
            ["tsurumaki_maki.rsp"] = new("tsurumaki_maki", "3D"),
            ["tsurumaki_maki_sv.rsp"] = new("tsurumaki_maki_sv", "3D"),
            ["working_cat.rsp"] = new("working_cat", "3D"),
            ["yuzuki_yukari.rsp"] = new("yuzuki_yukari", "3D"),
        };
        string programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        if (programFiles.Length == 0) return models;
        string directory = Path.Combine(programFiles, "RecotteStudio", "models");
        if (!Directory.Exists(directory)) return models;
        try
        {
            foreach (string path in Directory.EnumerateFiles(directory, "*.rsp"))
                models[Path.GetFileName(path)] = ReadPack(path);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return models;
    }

    private static Model? ReadPack(string path)
    {
        try
        {
            using BinaryReader reader = new(File.OpenRead(path));
            if (!reader.ReadBytes(8).AsSpan().SequenceEqual("RSpeaker"u8)) return null;
            var header = ReadJson(reader, reader.ReadInt32()) as JsonObject;
            if (header is null || !JsonAccess.TryGetInt32(header, "version", out int version)) return null;
            var info = version switch
            {
                1 when JsonNode.DeepEquals(header["encrypt"], JsonValue.Create(false)) => ReadVersionOneInfo(reader),
                2 => header["contents-info"] as JsonObject,
                _ => null
            };
            if (info is null || !JsonAccess.TryGetString(info, "uk", out string key)) return null;
            bool model = JsonAccess.TryGetString(info, "model-file", out string name) &&
                name.EndsWith(".smodel", StringComparison.OrdinalIgnoreCase);
            bool images = info["image-files"] is JsonArray { Count: > 0 };
            if (model && !info.ContainsKey("image-files")) return new(key, "3D");
            if (images && !info.ContainsKey("model-file")) return new(key, "2D");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or ArgumentException) { }
        return null;
    }

    private static JsonObject? ReadVersionOneInfo(BinaryReader reader)
    {
        if (ReadJson(reader, reader.ReadInt32()) is not JsonArray index) return null;
        long payloadLength = reader.ReadInt64();
        if (payloadLength != reader.BaseStream.Length - reader.BaseStream.Position) return null;
        foreach (var entry in index.OfType<JsonObject>())
        {
            if (!JsonAccess.TryGetString(entry, "p", out string name) || name != "info.json") continue;
            if (!JsonAccess.TryGetInt32(entry, "o", out int offset) || offset < 0 ||
                !JsonAccess.TryGetInt32(entry, "s", out int size) || size <= 0 ||
                !JsonAccess.TryGetInt32(entry, "f", out int fullSize) || fullSize != size ||
                offset > payloadLength - size) return null;
            reader.BaseStream.Seek(offset, SeekOrigin.Current);
            return ReadJson(reader, size) as JsonObject;
        }
        return null;
    }

    private static JsonNode? ReadJson(BinaryReader reader, int length)
    {
        if (length <= 0 || length > 4 * 1024 * 1024 || length > reader.BaseStream.Length - reader.BaseStream.Position)
            return null;
        return JsonNode.Parse(reader.ReadBytes(length));
    }
}
