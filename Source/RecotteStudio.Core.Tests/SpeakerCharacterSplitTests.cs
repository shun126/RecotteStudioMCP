using System.Text;
using System.Text.Json.Nodes;

namespace RecotteStudio.Core.Tests;

public sealed class SpeakerCharacterSplitTests : IDisposable
{
    private readonly string directory = Directory.CreateTempSubdirectory("RecotteSplit-").FullName;
    public void Dispose() => Directory.Delete(directory, true);

    [Fact]
    public void Split_CutsTheCharacterIntoPartsThatKeepEverythingElse()
    {
        JsonObject root = Sample("015SpeakerActions");
        (TimelineObjectId id, int objectIndex, JsonObject original) = First(root, "Speaker Character");
        JsonArray before = (JsonArray)root["layers"]![id.LayerIndex]!["layer-objects"]!.DeepClone();
        int maximumKey = AllKeys(root).Max();
        decimal end = original["end-time"]!.GetValue<decimal>();
        RecotteProjectDocument document = Load(root);
        Assert.True(Assert.Single(document.GetTimelineEntries(), entry => entry.ObjectId == id).Capabilities.CanSplit);

        ProjectBatchResult result = document.ApplyOperations(new ProjectOperation[]
            { new SplitSpeakerCharacterOperation(new TimelineObjectIdReference(id), new[] { new ProjectTime(10m), new ProjectTime(25m) }) });

        Assert.True(result.Success, Messages(result));
        ProjectOperationResult operation = Assert.Single(result.OperationResults);
        TimelineObjectId[] created = { new(id.LayerIndex, maximumKey + 1), new(id.LayerIndex, maximumKey + 2) };
        Assert.Equal(created, operation.CreatedObjectIds);
        Assert.Equal(created[0], operation.CreatedObjectId);
        Assert.Equal(id.ToString(), operation.Target);

        string output = Path.Combine(directory, "split.ccproj");
        document.SaveCopy(output);
        JsonObject savedRoot = JsonNode.Parse(File.ReadAllText(output))!.AsObject();
        JsonArray objects = savedRoot["layers"]![id.LayerIndex]!["layer-objects"]!.AsArray();
        Assert.Equal(before.Count + 2, objects.Count);
        // The parts follow the original in order, and are copies of it apart from their key and time range.
        (int Key, decimal Start, decimal End)[] parts = { (id.ObjectKey, 0m, 10m), (created[0].ObjectKey, 10m, 25m), (created[1].ObjectKey, 25m, end) };
        for (int part = 0; part < parts.Length; part++)
        {
            JsonObject saved = objects[objectIndex + part]!.AsObject();
            JsonObject expected = (JsonObject)original.DeepClone();
            expected["objkey"] = parts[part].Key;
            expected["start-time"] = parts[part].Start;
            expected["end-time"] = parts[part].End;
            Assert.True(JsonNode.DeepEquals(Normalize(expected), Normalize(saved)), saved.ToJsonString());
        }
        // Voices and actions stay where they were.
        JsonObject[] others = objects.OfType<JsonObject>().Where(item => item["type"]!.GetValue<string>() != "Speaker Character").ToArray();
        JsonObject[] othersBefore = before.OfType<JsonObject>().Where(item => item["type"]!.GetValue<string>() != "Speaker Character").ToArray();
        Assert.Equal(othersBefore.Length, others.Length);
        for (int index = 0; index < others.Length; index++) Assert.True(JsonNode.DeepEquals(othersBefore[index], others[index]));
        Assert.Equal(root["setting"]!["duration"]!.GetValue<decimal>(), savedRoot["setting"]!["duration"]!.GetValue<decimal>());

        RecotteProjectDocument reloaded = RecotteProject.Load(output);
        Assert.True(reloaded.Validate().IsValid);
        Assert.Equal(3, reloaded.GetTimelineEntries().Count(entry => entry.LayerIndex == id.LayerIndex && entry.ObjectType == "Speaker Character"));
    }

    [Fact]
    public void Split_LetsEachPartBePlacedAndTurnedOnItsOwn()
    {
        JsonObject root = Sample("006OneCharacter");
        (TimelineObjectId id, _, _) = First(root, "Speaker Character");
        RecotteProjectDocument document = Load(root);
        ProjectBatchResult split = document.ApplyOperations(new ProjectOperation[]
            { new SplitSpeakerCharacterOperation(new ObjectKeyReference(id.ObjectKey), new[] { new ProjectTime(4m) }) });
        Assert.True(split.Success, Messages(split));
        TimelineObjectId closeUp = Assert.Single(split.OperationResults[0].CreatedObjectIds!);
        string output = Path.Combine(directory, "split.ccproj");
        document.SaveCopy(output);

        RecotteProjectDocument cut = RecotteProject.Load(output);
        ProjectBatchResult framed = cut.ApplyOperations(new ProjectOperation[]
        {
            new SetObjectBoundsOperation(new TimelineObjectIdReference(closeUp), 560m, 80m, 800m, 800m),
            new SetObjectAppearanceOperation(new TimelineObjectIdReference(closeUp), Flip: ObjectFlip.Horizontal),
        });

        Assert.True(framed.Success, Messages(framed));
        TimelineEntryView first = Assert.Single(cut.GetTimelineEntries(), entry => entry.ObjectId == id);
        TimelineEntryView second = Assert.Single(cut.GetTimelineEntries(), entry => entry.ObjectId == closeUp);
        Assert.Equal(new ObjectBounds(1560m, 720m, 360m, 360m), first.Bounds);
        Assert.Equal(new ObjectBounds(560m, 80m, 800m, 800m), second.Bounds);
        Assert.Equal((0m, 4m), (first.StartTime!.Value.TotalSeconds, first.EndTime!.Value.TotalSeconds));
        Assert.Equal((4m, 10m), (second.StartTime!.Value.TotalSeconds, second.EndTime!.Value.TotalSeconds));
    }

    [Fact]
    public void Split_MovesEachEffectToThePartThatHoldsIt()
    {
        JsonObject root = Sample("006OneCharacter");
        (TimelineObjectId id, _, _) = First(root, "Speaker Character");
        TimelineObjectIdReference target = new(id);
        RecotteProjectDocument document = Load(root);

        ProjectBatchResult result = document.ApplyOperations(new ProjectOperation[]
        {
            new AddClipEffectOperation(target, "Alpha Fade", new(1m)),
            new AddClipEffectOperation(target, "Vibration", new(1m), new(4m)),
            new AddClipEffectOperation(target, "Alpha Fade Out", new(1m)),
            new SplitSpeakerCharacterOperation(target, new[] { new ProjectTime(3m), new ProjectTime(6m) }),
        });

        Assert.True(result.Success, Messages(result));
        TimelineObjectId[] created = result.OperationResults[3].CreatedObjectIds!.ToArray();
        Assert.Equal(new[] { ("Alpha Fade", 0m, 1m) }, Effects(document, id));
        Assert.Equal(new[] { ("Vibration", 1m, 1m) }, Effects(document, created[0]));
        Assert.Equal(new[] { ("Alpha Fade Out", 3m, 1m) }, Effects(document, created[1]));
    }

    [Fact]
    public void Split_RejectsEffectsThatASplitTimeWouldCut()
    {
        JsonObject root = Sample("006OneCharacter");
        (TimelineObjectId id, _, _) = First(root, "Speaker Character");
        TimelineObjectIdReference target = new(id);

        AssertRejected(root, "RC4954",
            new AddClipEffectOperation(target, "Vibration", new(3m), new(2m)),
            new SplitSpeakerCharacterOperation(target, new[] { new ProjectTime(3m) }));
        AssertRejected(root, "RC4954",
            new AddClipEffectOperation(target, "Alpha Fade Out", new(2m)),
            new SplitSpeakerCharacterOperation(target, new[] { new ProjectTime(9m) }));
    }

    [Theory]
    [InlineData(new double[0])]
    [InlineData(new[] { 0.0 })]
    [InlineData(new[] { 10.0 })]
    [InlineData(new[] { 11.0 })]
    [InlineData(new[] { 5.0, 5.0 })]
    [InlineData(new[] { 6.0, 5.0 })]
    [InlineData(new[] { 5.0, 5.01 })]
    [InlineData(new[] { 9.99 })]
    public void Split_RejectsTimesOutsideTheCharacterOutOfOrderOrShorterThanAFrame(double[] times)
    {
        JsonObject root = Sample("006OneCharacter");
        (TimelineObjectId id, _, _) = First(root, "Speaker Character");
        AssertRejected(root, "RC4952", new SplitSpeakerCharacterOperation(new TimelineObjectIdReference(id),
            times.Select(time => new ProjectTime((decimal)time)).ToArray()));
    }

    [Fact]
    public void Split_RejectsOtherObjectsKeyframesAndLocks()
    {
        JsonObject voice = Sample("007OneCharacterWithVoice");
        (TimelineObjectId voiceId, _, _) = First(voice, "Speaker Voice");
        AssertRejected(voice, "RC4951", new SplitSpeakerCharacterOperation(new TimelineObjectIdReference(voiceId), new[] { new ProjectTime(1m) }));

        JsonObject animated = Sample("006OneCharacter");
        (TimelineObjectId id, _, _) = First(animated, "Speaker Character");
        Object(animated, id)["properties"]!["CharBounds"]!["keyframes"] = new JsonArray(new JsonObject { ["time"] = 0.0 });
        Assert.False(Assert.Single(Load(animated).GetTimelineEntries(), entry => entry.ObjectId == id).Capabilities.CanSplit);
        AssertRejected(animated, "RC4953", Split(id, 4m));

        foreach ((bool lockLayer, string? objectLock) in new[] { (true, (string?)null), (false, "tl-locked"), (false, "locked") })
        {
            JsonObject locked = Sample("006OneCharacter");
            if (lockLayer) locked["layers"]![id.LayerIndex]!["locked"] = true;
            if (objectLock is not null) Object(locked, id)[objectLock] = true;
            Assert.False(Assert.Single(Load(locked).GetTimelineEntries(), entry => entry.ObjectId == id).Capabilities.CanSplit);
            AssertRejected(locked, "RC4207", Split(id, 4m));
        }
    }

    // A layer inserted later in the same batch shifts the parts' layer, and the reported parts follow it.
    [Fact]
    public void Split_ReportsPartsOnTheLayerTheyEndUpOn()
    {
        JsonObject root = Sample("006OneCharacter");
        (TimelineObjectId id, _, _) = First(root, "Speaker Character");
        RecotteProjectDocument document = Load(root);

        ProjectBatchResult result = document.ApplyOperations(new ProjectOperation[]
        {
            Split(id, 4m),
            new AddVideoLayerOperation("背景", 0),
        });

        Assert.True(result.Success, Messages(result));
        TimelineObjectId part = Assert.Single(result.OperationResults[0].CreatedObjectIds!);
        Assert.Equal(id.LayerIndex + 1, part.LayerIndex);
        Assert.Equal(part, result.OperationResults[0].CreatedObjectId);
        Assert.Equal(4m, Assert.Single(document.GetTimelineEntries(), entry => entry.ObjectId == part).StartTime!.Value.TotalSeconds);
    }

    [Fact]
    public void Capabilities_ReportCharacterSplitting()
    {
        Assert.True(RecotteProject.Load(TestProjects.EmptyProject).Capabilities.CanSplitSpeakerCharacter);
        Assert.Null(Load(Sample("006OneCharacter")).ApplyOperations(new ProjectOperation[] { new AddVideoLayerOperation() })
            .OperationResults[0].CreatedObjectIds);
    }

    private static SplitSpeakerCharacterOperation Split(TimelineObjectId id, decimal at) =>
        new(new TimelineObjectIdReference(id), new[] { new ProjectTime(at) });

    private static (string Key, decimal Start, decimal Duration)[] Effects(RecotteProjectDocument document, TimelineObjectId id) =>
        document.GetClipEffects(id).Select(effect => (effect.EffectKey, effect.Start, effect.Duration)).ToArray();

    private static void AssertRejected(JsonObject root, string code, params ProjectOperation[] operations)
    {
        RecotteProjectDocument document = Load(root);
        long revision = document.Revision;
        ProjectBatchResult result = document.ApplyOperations(operations);
        Assert.False(result.Success);
        Assert.Equal(code, result.Diagnostics.First(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error).Code);
        Assert.Equal(revision, document.Revision);
    }

    // Numbers are compared by value, so 10 and 10.0 match.
    private static JsonNode Normalize(JsonNode node) => JsonNode.Parse(node.ToJsonString().Replace(".0,", ",").Replace(".0]", "]").Replace(".0}", "}"))!;

    private static IEnumerable<int> AllKeys(JsonObject root) => root["layers"]!.AsArray().OfType<JsonObject>()
        .SelectMany(layer => layer["layer-objects"]!.AsArray().OfType<JsonObject>()).Select(item => item["objkey"]!.GetValue<int>());

    private static JsonObject Sample(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(TestProjects.RepositoryRoot,
        "Documents", "RecotteProjects", name, name + ".ccproj")))!.AsObject();
    private static RecotteProjectDocument Load(JsonObject root) => RecotteProject.Load(new MemoryStream(Encoding.UTF8.GetBytes(root.ToJsonString())));

    private static (TimelineObjectId Id, int ObjectIndex, JsonObject Object) First(JsonObject root, string type)
    {
        JsonArray layers = root["layers"]!.AsArray();
        for (int layer = 0; layer < layers.Count; layer++)
        {
            JsonArray objects = layers[layer]!["layer-objects"]!.AsArray();
            for (int index = 0; index < objects.Count; index++)
                if (objects[index]!["type"]!.GetValue<string>() == type)
                    return (new(layer, objects[index]!["objkey"]!.GetValue<int>()), index, (JsonObject)objects[index]!.DeepClone());
        }
        throw new InvalidOperationException($"The sample has no {type} object.");
    }

    private static JsonObject Object(JsonObject root, TimelineObjectId id) => root["layers"]![id.LayerIndex]!["layer-objects"]!
        .AsArray().OfType<JsonObject>().Single(item => item["objkey"]!.GetValue<int>() == id.ObjectKey);

    private static string Messages(ProjectBatchResult result) => string.Join("; ", result.Diagnostics.Select(item => $"{item.Code}: {item.Message}"));
}
