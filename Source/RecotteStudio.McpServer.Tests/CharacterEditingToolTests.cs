using RecotteStudio.Core;
using RecotteStudio.McpServer;

namespace RecotteStudio.McpServer.Tests;

public sealed class CharacterEditingToolTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("recotte-character-tools-").FullName;
    public void Dispose() => Directory.Delete(root, true);

    [Fact]
    public async Task CharacterTimePositionAndSizeCanBePreviewedAndSavedTogether()
    {
        string input = Path.Combine(root, "input.ccproj");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OneCharacter.ccproj"), input);
        byte[] original = File.ReadAllBytes(input);
        RecotteToolService service = new(new(new(root)), new(), new());
        TimelineEntryView character = Assert.Single(RecotteProject.Load(input).GetTimelineEntries(),
            entry => entry.ObjectType == "Speaker Character");
        Assert.True(character.Capabilities.CanMove);
        Assert.True(character.Capabilities.CanSetBounds);
        TimelineObjectId id = character.ObjectId!.Value;
        var target = new TimelineObjectTargetDto(LayerIndex: id.LayerIndex, ObjectKey: id.ObjectKey);
        ProjectOperationDto[] operations = {
            new("moveTimelineObject", Target: target, Start: 2m, End: 8m),
            new("setObjectBounds", Target: target, X: 100m, Y: 50m, Width: 400m, Height: 800m),
        };

        Assert.True(service.PreviewOperations(input, operations).Success);
        Assert.Equal(original, File.ReadAllBytes(input));
        string output = Path.Combine(root, "edited.ccproj");
        var result = await service.ApplyOperationsAndSaveCopyAsync(input, output, false, operations, default);

        Assert.True(result.Success, result.Message);
        RecotteProjectDocument saved = RecotteProject.Load(output);
        TimelineEntryView edited = Assert.Single(saved.GetTimelineEntries(), entry => entry.ObjectId == id);
        Assert.Equal(2m, edited.StartTime!.Value.TotalSeconds);
        Assert.Equal(8m, edited.EndTime!.Value.TotalSeconds);
        Assert.Equal(new ObjectBounds(100m, 50m, 400m, 800m), edited.Bounds);
        Assert.True(saved.Validate().IsValid);
        Assert.Equal(original, File.ReadAllBytes(input));
    }

    [Fact]
    public async Task CharacterCanBeSplitIntoCutsAndEachCutFramedInALaterCall()
    {
        string input = Path.Combine(root, "input.ccproj");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", "OneCharacter.ccproj"), input);
        RecotteToolService service = new(new(new(root)), new(), new());
        TimelineEntryView character = Assert.Single(RecotteProject.Load(input).GetTimelineEntries(),
            entry => entry.ObjectType == "Speaker Character");
        Assert.True(character.Capabilities.CanSplit);
        TimelineObjectId id = character.ObjectId!.Value;
        var target = new TimelineObjectTargetDto(LayerIndex: id.LayerIndex, ObjectKey: id.ObjectKey);
        decimal end = character.EndTime!.Value.TotalSeconds;
        decimal cut = end / 2;

        string split = Path.Combine(root, "split.ccproj");
        var result = await service.ApplyOperationsAndSaveCopyAsync(input, split, false,
            new ProjectOperationDto[] { new("splitSpeakerCharacter", Target: target, At: new[] { cut }) }, default);
        Assert.True(result.Success, result.Message);
        TimelineEntryView[] parts = RecotteProject.Load(split).GetTimelineEntries()
            .Where(entry => entry.ObjectType == "Speaker Character").ToArray();
        Assert.Equal(2, parts.Length);
        Assert.Equal(id, parts[0].ObjectId);
        TimelineObjectId closeUp = parts[1].ObjectId!.Value;
        Assert.Equal(cut, parts[1].StartTime!.Value.TotalSeconds);

        string framed = Path.Combine(root, "framed.ccproj");
        result = await service.ApplyOperationsAndSaveCopyAsync(split, framed, false, new ProjectOperationDto[]
        {
            new("setObjectBounds", Target: new(LayerIndex: closeUp.LayerIndex, ObjectKey: closeUp.ObjectKey), X: 560m, Y: 80m, Width: 800m, Height: 800m),
        }, default);
        Assert.True(result.Success, result.Message);
        RecotteProjectDocument saved = RecotteProject.Load(framed);
        Assert.Equal(parts[0].Bounds, Assert.Single(saved.GetTimelineEntries(), entry => entry.ObjectId == id).Bounds);
        Assert.Equal(new ObjectBounds(560m, 80m, 800m, 800m), Assert.Single(saved.GetTimelineEntries(), entry => entry.ObjectId == closeUp).Bounds);
        Assert.True(saved.Validate().IsValid);
    }
}
