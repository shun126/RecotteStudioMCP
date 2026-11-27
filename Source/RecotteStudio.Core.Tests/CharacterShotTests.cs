using System.Text;
using System.Text.Json.Nodes;

namespace RecotteStudio.Core.Tests;

public sealed class CharacterShotTests
{
    private static JsonObject Sample(string sample) => JsonNode.Parse(File.ReadAllText(Path.Combine(
        TestProjects.RepositoryRoot, "Documents", "RecotteProjects", sample, sample + ".ccproj")))!.AsObject();

    private static RecotteProjectDocument Load(JsonObject json) =>
        RecotteProject.Load(new MemoryStream(Encoding.UTF8.GetBytes(json.ToJsonString())));

    private static JsonObject Layer(JsonObject root) => root["layers"]!.AsArray().OfType<JsonObject>()
        .First(layer => (string?)layer["type"] == "Speaker");

    [Theory]
    [InlineData("007OneCharacterWithVoice")]
    [InlineData("015SpeakerActions")]
    public void SplittingPreservesOtherTimelineObjectsAndMetadata(string sample)
    {
        JsonObject original = Sample(sample);
        var objects = Layer(original)["layer-objects"]!.AsArray();
        objects[0]!["future-field"] = "preserved";
        var document = Load(original);
        var first = document.GetTimelineEntries().First(e => e.ObjectType == "Speaker Character");
        var id = first.ObjectId!.Value;
        var result = document.ApplyOperations(new ProjectOperation[] {
            new SplitTimelineObjectOperation(new TimelineObjectIdReference(id), new(3)) });
        Assert.True(result.Success, string.Join(", ", result.Diagnostics));
        Assert.Empty(result.AudioRegenerationRequired);
        string directory = Directory.CreateTempSubdirectory().FullName;
        try
        {
            string output = Path.Combine(directory, "cut.ccproj");
            document.SaveCopy(output);
            var saved = JsonNode.Parse(File.ReadAllText(output))!.AsObject();
            var after = Layer(saved)["layer-objects"]!.AsArray();
            Assert.Equal(3m, (decimal)after[0]!["end-time"]!);
            Assert.Equal(3m, (decimal)after[1]!["start-time"]!);
            Assert.Equal(first.EndTime!.Value.TotalSeconds, (decimal)after[1]!["end-time"]!);
            Assert.Equal("preserved", (string?)after[1]!["future-field"]);
            Assert.True((int)after[1]!["objkey"]! > objects.Max(o => (int)o!["objkey"]!));
            for (int i = 1; i < objects.Count; i++) Assert.True(JsonNode.DeepEquals(objects[i], after[i + 1]));
            Assert.True(JsonNode.DeepEquals(original["speakers"], saved["speakers"]));
            Assert.True(JsonNode.DeepEquals(original["telop-frames"], saved["telop-frames"]));
            Assert.True(RecotteProject.Load(output).Validate().IsValid);
        }
        finally { Directory.Delete(directory, true); }
    }

    [Theory]
    [InlineData("layerLock", "RC4207")]
    [InlineData("objectLock", "RC4207")]
    [InlineData("keyframes", "RC4951")]
    [InlineData("effect", "RC4951")]
    [InlineData("endpoint", "RC4952")]
    public void RejectsUnsafeSplit(string variant, string code)
    {
        JsonObject root = Sample("016CharacterCuts");
        var layer = Layer(root);
        var clip = layer["layer-objects"]![0]!;
        if (variant == "layerLock") layer["locked"] = true;
        if (variant == "objectLock") clip["tl-locked"] = true;
        if (variant == "keyframes") clip["properties"]!["CharBounds"]!["keyframes"]!.AsArray().Add(new JsonObject());
        if (variant == "effect") clip["sub-objects"]!.AsArray().Add(new JsonObject());
        var document = Load(root);
        var result = document.ApplyOperations(new ProjectOperation[] {
            new SplitTimelineObjectOperation(new ObjectKeyReference(1000), new(variant == "endpoint" ? 5 : 2)) });
        Assert.False(result.Success);
        Assert.Contains(result.Diagnostics, d => d.Code == code);
        Assert.Equal(0, document.Revision);
    }

    [Fact]
    public void BoundsKeyframesAreReportedWithoutInterpretingUnknownEntries()
    {
        var root = Sample("017CharacterBoundsKeyframes");
        Assert.All(Load(root).GetTimelineEntries().Where(e => e.ObjectType == "Speaker Character"),
            entry => Assert.Empty(entry.BoundsKeyframes!));
        var clip = Layer(root)["layer-objects"]![0]!;
        var raw = clip["properties"]!["CharBounds"]!["keyframes"]!.AsArray();
        raw.Add(new JsonObject { ["future-key"] = 17 });
        var document = Load(root);
        var entry = document.GetTimelineEntries().First(e => e.ObjectType == "Speaker Character");
        Assert.True(JsonNode.DeepEquals(raw, entry.BoundsKeyframes));
        entry.BoundsKeyframes!.Clear();
        Assert.False(entry.Capabilities.CanSetBounds);
        Assert.False(entry.Capabilities.CanSplit);
        Assert.False(document.Capabilities.CanEditBoundsKeyframes);
        Assert.Single(document.GetTimelineEntries().First(e => e.ObjectType == "Speaker Character").BoundsKeyframes!);
    }

    [Fact]
    public void CameraKeepsUnknownPropertiesAndRespectsLocksAndAnimatedCameras()
    {
        var root = Sample("018CharacterCamera");
        var clip = Layer(root)["layer-objects"]![0]!;
        var camera = clip["properties"]!["Camera"]!;
        camera["p-value"]!["future"] = "retain";
        var target = new ObjectKeyReference(1000);
        var set = new SetCharacterCameraOperation(target, LookAt: new decimal[] { 0, 12, 0 });
        var document = Load(root);
        var edited = document.ApplyOperations(new ProjectOperation[] { set });
        Assert.True(edited.Success);
        var after = JsonNode.Parse((string)edited.Changes.Single().After!)!;
        var expected = camera["p-value"]!.DeepClone();
        expected["tar"] = new JsonArray(0, 12, 0);
        Assert.True(JsonNode.DeepEquals(expected, after));

        clip["tl-locked"] = true;
        Assert.Contains(Load(root).ApplyOperations(new ProjectOperation[] { set }).Diagnostics, d => d.Code == "RC4207");
        clip["tl-locked"] = false;
        camera["keyframes"]!.AsArray().Add(new JsonObject());
        Assert.Contains(Load(root).ApplyOperations(new ProjectOperation[] { set }).Diagnostics, d => d.Code == "RC4955");
    }

    [Theory]
    [InlineData("konomi_mai", "konomi_mai.rsp", "3D")]
    [InlineData("working_cat", "working_cat.rsp", "3D")]
    [InlineData("koharu_rikka", "koharu_rikka.rsp", "3D")]
    [InlineData("SD-Sora", "SD-Sora.rsp", "2D")]
    [InlineData("frimomen", "2D-frimomen.rsp", "2D")]
    [InlineData("working_cat", "2D-working_cat.rsp", "unknown")]
    [InlineData("my_character", "my_character.rsp", "unknown")]
    public void ModelMetadataControlsInspectionAndCameraEdits(string key, string filename, string expected)
    {
        var json = Sample("018CharacterCamera");
        var registration = json["speakers"]![0]!;
        registration["key"] = key;
        registration["file"] = "file://C:/Program Files/RecotteStudio/models/" + filename;
        Layer(json)["properties"]!["Speaker"]!["p-value"] = key;
        var document = Load(json);
        var clip = document.GetTimelineEntries().First(e => e.ObjectType == "Speaker Character");
        bool enabled = expected == "3D";
        Assert.Equal(expected, document.Speakers.Single().ModelType);
        Assert.Equal(expected, clip.ModelType);
        Assert.Equal(enabled, document.Capabilities.CanEditCharacterCamera);
        Assert.Equal(enabled, clip.Capabilities.CanSetCamera);
        Assert.Equal(enabled, clip.Capabilities.CanResetCamera);
        Assert.Equal(enabled, clip.Camera is not null);
        var edit = document.ApplyOperations(new ProjectOperation[] {
            new SetCharacterCameraOperation(new ObjectKeyReference(1000), new decimal[] { 1, 18, -26 }),
            new ResetCharacterCameraOperation(new ObjectKeyReference(1000)) });
        Assert.Equal(enabled, edit.Success);
        if (!enabled) Assert.Contains(edit.Diagnostics, d => d.Code == "RC4955");
    }

    [Fact]
    public void CameraRejects2DAndFailedDuplicateRollsBackCamera()
    {
        var target = new ObjectKeyReference(1000);
        var twoD = Load(Sample("008TwoCharacters"));
        var first = twoD.GetTimelineEntries().First(e => e.ObjectType == "Speaker Character");
        var unsupported = twoD.ApplyOperations(new ProjectOperation[] {
            new ResetCharacterCameraOperation(new TimelineObjectIdReference(first.ObjectId!.Value)) });
        Assert.Contains(unsupported.Diagnostics, d => d.Code == "RC4955");

        var document = Load(Sample("018CharacterCamera"));
        var before = document.GetTimelineEntries().First().Camera!;
        var failed = document.ApplyOperations(new ProjectOperation[] {
            new SetCharacterCameraOperation(target, new decimal[] { 4, 8, -30 }),
            new DuplicateTimelineObjectOperation(target, new(2), new(4)) });
        Assert.Contains(failed.Diagnostics, d => d.Code == "RC4953");
        Assert.Equal(before.Position, document.GetTimelineEntries().First().Camera!.Position);
        Assert.Equal(0, document.Revision);
    }
}
