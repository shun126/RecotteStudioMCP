# RecotteStudio.Core

`RecotteStudio.Core` is an unofficial .NET SDK for conservative access to Recotte Studio `.ccproj` JSON. It reads and validates projects, preserves unknown fields, offers transactional editing for verified Speaker Voice cases, saves verified copies, and overwrites a loaded source only with conflict detection and a backup. It has no console, UI, MCP, CLI, or GUI dependency; those belong in separate adapter layers.

It can also create a sanitized empty 1.8.5.0 project, register and place PNG/MP4 assets, add annotation-track text boxes from verified object templates, and import a character-only Speaker layer from a donor project that was previously saved by Recotte Studio.

Use `SplitTimelineObjectOperation` or `DuplicateTimelineObjectOperation` on a plain Speaker Character. Times are absolute timeline seconds. Both return the new clip's ID in the batch operation result. `SetCharacterCameraOperation` accepts position and look-at XYZ vectors on characters identified as 3D from model metadata. `ResetCharacterCameraOperation` restores those vectors from the Speaker layer. Inspect `GetTimelineEntries()` for per-clip capabilities, camera values and the stored bounds keyframe array. Animated bounds are read-only.

## Compatibility

Capabilities come from an `IProjectFormatProfile`. Four-part versions in the `1.8.x.x` family use the same supported compatibility profile; other unknown versions never borrow it. The SDK performs no migration or `app_version` rewrite.

| Recotte Studio | Level | Load | Validate | Edit existing | Add text-only voice | SaveCopy | Backed-up Save |
| --- | --- | --- | --- | --- | --- | --- | --- |
| 1.8.5.0 | Supported (verified from repository samples) | Yes | Yes | Yes, constrained | Yes, template clone | Yes | Yes |
| 1.8.5.5 | Supported (repository samples, via the 1.8.x.x profile) | Yes | Yes | Yes, constrained | Yes, template clone | Yes | Yes |
| Other 1.8.x.x | Supported (accepted as compatible) | Yes | Yes | Yes, constrained | Yes, template clone | Yes | Yes |
| 1.7.1.2 | ReadOnly (unverified) | Yes | Warning | No | No | No | No |
| Other/invalid | Unsupported | JSON permitting | Warning | No | No | No | No |

`document.ProjectCompatibility` exposes the level, reason, diagnostics, and explicit per-operation booleans. Loading an unsupported but parseable document is intentional so callers can inspect known read-only views and retained unknown data.

## Basic use

```csharp
RecotteProjectDocument document = RecotteProject.Load("Project.ccproj");
ProjectValidationResult validation = document.Validate();
foreach (ProjectDiagnostic diagnostic in validation.Diagnostics)
    Handle(diagnostic.Code, diagnostic.Severity, diagnostic.JsonPath);
```

Create an empty document without requiring a donor character project:

```csharp
RecotteProjectDocument empty = RecotteProject.Create(new ProjectCreationRequest("New Project", destinationDirectory));
empty.SaveCopy(Path.Combine(destinationDirectory, "New Project.ccproj"));
```

The initial Speaker layer, `AddSpeakerLayer`, and `ImportCharacter` set `LinkFolder` to a file URI for `<project directory>/voice/<layer name>`. The directory is the loaded `.ccproj` file's parent or `ProjectCreationRequest.ProjectDirectory` for a new document. Windows-invalid filename characters become `_`, trailing spaces and dots are removed, and reserved device names are prefixed with `_`. Editing only sets the link. After a successful `Save` or `SaveCopy`, any missing directory that a Speaker layer links to directly under `<project directory>/voice` is created; links elsewhere, such as a donor's folder, are left alone. If a directory cannot be created the save still succeeds and `ProjectSaveResult.Warnings` contains `RC5402`. A document loaded from a stream has no project directory, so new/imported links remain empty. Existing layers' links are preserved. Saving a copy elsewhere keeps the configured absolute links.

The screen is 1920 by 1080 unless the request gives another `Width` and `Height` (256 to 7680 each). For a vertical short, request 1080 by 1920; the template's telop frames are relaid out for that screen as `SetProjectSize` does:

```csharp
RecotteProjectDocument vertical = RecotteProject.Create(new ProjectCreationRequest("Short", destinationDirectory, 1080, 1920));
```

Creation fails before a document is returned when the embedded template or generated settings do not satisfy the
verified 1.8.5.0 creation contract. `ValidateCreatedProject` combines normal validation with the required version,
timestamp, GUID, project name, directory URI, canvas, initial layers, and style invariants. `SaveCopy` repeats these
creation checks after reloading its temporary file and publishes the destination only after they pass.

A donor project is required only when importing a specific character. It supplies the opaque speaker registration, actions, character object, and layer properties that cannot be reconstructed safely from an `.rsp` path alone. Speaker Voice and audio file items are never imported.

`ImportCharacter` (batch: `ImportCharacterOperation`) fills the target's empty Speaker layer or inserts a layer right after the last Speaker layer. The donor's telop frames replace the target's because Recotte Studio fits them around every character's position, so the donor must contain every speaker already registered in the target, the same text styles, and every telop frame the target's Speaker layers and their Speaker Voices use (`RC4606`). The imported layer keeps the donor layer's name unless `LayerName` is given; a name used by another layer fails with `RC4607`. `LinkFolder` defaults to a file URI for `<project directory>/voice/<layer name>` so that generated voices are not written into the donor's folder, and `TelopTargetLayer`, which names a layer, is pointed at the target layer holding the same character, or cleared when that character is not imported. A later import links back a layer imported earlier whose donor counterpart targeted it.

```csharp
RecotteProjectDocument donor = RecotteProject.Load("Cast.ccproj");
ProjectBatchResult cast = document.ApplyOperations(
[
    new ImportCharacterOperation(donor, "2D-スーツ男性", new ProjectTime(0m), new ProjectTime(60m)),
    new ImportCharacterOperation(donor, "2D-スーツ女性", new ProjectTime(0m), new ProjectTime(60m), "聞き手"),
]);
```

Paths passed to file APIs are made absolute before I/O. `Load(Stream)` and `TryLoad(Stream)` do not own, close, or dispose the supplied stream. A stream-loaded document has no `SourcePath`, so `Save()` is rejected.

Transactional editing isolates changes until complete validation succeeds:

```csharp
using ProjectEditSession edit = document.BeginEdit();
EditResult staged = edit.Editor.UpdateSpeakerText(
    new UpdateSpeakerTextRequest(new TimelineObjectId(1, 1000), "new text"));
if (staged.Success)
    edit.Commit();
```

Move an existing supported voice with `MoveTimelineObject`. The same operation moves and resizes an Image or Figure on an Annot layer, a Video on a Video layer, a Speaker Character, or a Speaker Action in time: a fade-in stays at the start and a fade-out follows the end, and a Video keeps its playback speed by scaling its `StartTime`..`EndTime` source range with the clip. A clip joined to another by a transition fails with `RC4303`; `TimelineEntryCapabilities.CanMove` and `Capabilities.CanMoveClips` report availability. Reorder layers with `MoveLayer` (batch: `MoveLayerOperation`): the layer ends up at the given index (0 to the layer count minus one) and the layers in between shift by one, which changes what draws over what because layers draw in array order. The layer itself is unchanged, as in `014SwapTwoCharacters`, which is `008TwoCharacters` after swapping its Speaker tracks in Recotte Studio; moving a Speaker layer also reorders `speakers` to follow the Speaker layers, as that sample shows Recotte Studio does. A missing or locked layer fails with `RC4005` and an index out of range with `RC4003`. Batch results, changes, and audio-regeneration tracking are rebased to the final layout. `Capabilities.CanMoveLayer` reports availability. Add a Speaker layer without a character with `AddSpeakerLayer` (batch: `AddSpeakerLayerOperation`): it clones the Speaker layer of `001EmptyProject`, inserts it after the last Speaker layer unless an index is given, and names it `話者N` unless a name is given. One layer cannot mix speakers, so give each speaker a layer, then assign its character in Recotte Studio or fill it with `ImportCharacter`, which reuses an empty Speaker layer. A project lacking the layer's `標準スタイル` text style or `LowerFrame` telop frame fails with `RC4004`. `Capabilities.CanAddSpeakerLayer` reports availability and is false for such a project. Move a Speaker Voice to another Speaker layer with `MoveSpeakerVoiceToLayer` (batch: `MoveSpeakerVoiceToLayerOperation`): the speaker belongs to the layer's `Speaker` property, not to the voice, so this hands the line to that layer's speaker while keeping its text and time range. A voice using the source layer's `DefaultTextStyle` or `TelopFrame` switches to the target layer's, `start-snap` links to objects left behind are released, and because Recotte Studio numbers objects per layer, a key the target layer already uses is replaced with a newly allocated one (the result's target reports it). The target must be another unlocked Speaker layer (`RC4209`) and no voice there may overlap in time (`RC4211`). An audio-backed voice keeps the source speaker's audio, so moving it to a different speaker reports `RC4208` and `AudioRegenerationRequired`; moving it back within the same batch clears that. `Capabilities.CanMoveSpeakerVoiceToLayer` reports availability. Remove any unlocked timeline object with `RemoveTimelineObject`; when its file-item registration becomes unreferenced, the registration is pruned without deleting the asset file on disk. Add a voice with `AddTextOnlySpeakerVoice`; this deep-clones a verified text-only Speaker Voice from the same speaker layer and assigns the project-wide maximum `objkey` plus one. When the layer holds no voice yet, as in a newly created project, it falls back to the verified text-only voice embedded in this assembly. The embedded clone is offered only when the project's `text-styles`, `text-style-lib`, and `telop-frames` are semantically identical to the template's, because cloning it into a project with different definitions would leave dangling style and telop references that pass validation but break in Recotte Studio; a mismatch fails with `RC4405` instead of silently degrading. `Capabilities.CanAddTextOnlySpeakerVoice` reports whether a clone source is actually reachable, not only whether the version supports the operation. The allocation rule is provisional and injectable through `IObjectKeyAllocator`. Audio-backed voices, styled/fragmented text, locked content, and unsafe object types are rejected. Disposing without `Commit` rolls back.

```csharp
EditResult added = edit.Editor.AddTextOnlySpeakerVoice(new AddSpeakerTextRequest(
    new SpeakerLayerId(1), "new voice", new ProjectTime(2m), new ProjectTime(3m)));
```

Editor notes such as BGM, cut, image-change, and review suggestions can be placed on an `Annot` layer as text-box Figures. `AddAnnotationText` clones the object and its dedicated style from `010OneAnnotationText`; it registers the style only when absent and rejects a conflicting style definition.

```csharp
EditResult note = edit.Editor.AddAnnotationText(new AddAnnotationTextRequest(
    2, "編集メモ：ここからBGMを明るくする", new ProjectTime(5m), new ProjectTime(9m)));
```

Add an empty Video layer with `AddVideoLayer` (batch: `AddVideoLayerOperation`) when two videos must play at the same time. Layers draw in the order of the layers array, index 0 at the back, whatever their types. It clones the second Video layer of `013TwoVideos`, inserts it directly after the last Video layer as Recotte Studio does unless an index (0 to the layer count, else `RC4003`) is given, and names it `映像・音声N` with the lowest unused number unless a name is given; a blank or already used name fails with `RC4002`. Every later layer's index grows by one, so later operations in the same batch should refer to layers by name. The batch result reports `CreatedLayerIndex`. `Capabilities.CanAddVideoLayer` reports availability; `CanAddLayer` stays false because not every layer type is verified.

`AddAnnotationLayer` (batch: `AddAnnotationLayerOperation`) works the same way for an empty Annot layer: it clones the second Annot layer of `012TwoImages`, inserts it after the last Annot layer so that its images, annotation text, and stamps draw above every existing layer, or at the given index (index 0 makes it the backmost layer, for a background image), and names it `注釈N` unless a name is given. `Capabilities.CanAddAnnotationLayer` reports availability.

Move or resize an Image or Figure (a stamp or an annotation text box) on an Annot layer, a Video on a Video layer, or a Speaker Character with `SetObjectBounds` (batch: `SetObjectBoundsOperation`). It rewrites the object's `Bounds` rectangle `[x, y, width, height]` in project pixels, or a Speaker Character's `CharBounds`, which places the character on screen (the Speaker layer's own `CharBounds`, the default for characters added later in Recotte Studio, is left as it is); a null value keeps that part of the current rectangle, so an object can be moved without resizing it. Width and height must be positive, and at least one value is required (`RC4913`); other object types fail with `RC4911`, and keyframe-animated bounds with `RC4912`. Only a locked layer or a `locked` or `tl-locked` object blocks the edit (`RC4207`): the preview lock flags `st-locked` and `pv-locked` are ignored and kept at their existing values. `TimelineEntryView.Bounds` reports each object's current rectangle, `TimelineEntryCapabilities.CanSetBounds` whether it can be edited, and `Capabilities.CanSetObjectBounds` availability for the version. Change how an Image, Video, Figure, or Speaker Character looks with `SetObjectAppearance` (batch: `SetObjectAppearanceOperation`): `Opacity` (0 to 1), `Angle` (degrees, -360 to 360), `Flip` (`ObjectFlip`, saved as `none`, `x`, `y`, or `xy`, the values Recotte Studio uses for its flip modes), `Brightness` and `Contrast` (whole numbers, -100 to 100, 0 unchanged), `Gamma` (0.2 to 5, 1 unchanged), and a Speaker Character's `DefaultAction` (one of its layer's actions, resolved as in `AddSpeakerAction`, or an empty string for the character's own default). Null values are kept, and each value is written to the existing property of that name so its stored type is kept: a Figure has only `Angle`, and a Speaker Character has `Angle`, `Flip`, and `DefaultAction`. Recotte Studio's own limits for brightness, contrast, and gamma are not known, so these ranges stay well inside any plausible slider range. Unsupported targets or missing properties fail with `RC4941`, keyframe-animated values with `RC4942`, out-of-range values with `RC4943`, and an unknown default action with `RC4944`. `TimelineEntryView.Appearance` reports the current values, `TimelineEntryCapabilities.CanSetAppearance` whether the entry can change, and `Capabilities.CanSetObjectAppearance` availability.

```csharp
ProjectBatchResult layered = document.ApplyOperations(
[
    new AddVideoLayerOperation("ワイプ"),
    new AddVideoAssetOperation(new LayerNameReference("ワイプ"), "Wipe.mp4", "Project.ccproj", "wipe",
        new ProjectTime(2m), new ProjectTime(6m)),
]);

// The added video fills the screen; shrink it into the top-right corner in a later batch.
TimelineObjectId wipe = layered.OperationResults[1].CreatedObjectId!.Value;
document.ApplyOperations(
[
    new SetObjectBoundsOperation(new TimelineObjectIdReference(wipe), 1380m, 60m, 480m, 270m),
]);
```

Change the screen size of a project with `SetProjectSize` (batch: `SetProjectSizeOperation`), for example to turn a landscape project into a vertical short. It writes `setting.size` (and a non-zero `export-video-size`) and relays out the screen. An Image or Video that filled the old screen fills the new one: with `ScreenFit.Cover` (default) its `CropBounds` is narrowed to the centered part the new screen shows, and with `ScreenFit.Contain` it keeps the whole picture, centered with bands. Telop frames scale with the screen width and keep their height. Characters (`CharBounds` on the character and on its Speaker layer), stamps, annotation texts, and other images and videos keep their shape, scale with the shorter screen side (so a landscape-portrait swap keeps their size), and shrink only to fit. Every rectangle keeps how its free space is split before and after it, so whatever touched an edge still touches it. Locked layers, `locked` or `tl-locked` objects, and keyframe-animated rectangles are left as they are with an `RC4932` warning; a size outside 256 to 7680 fails with `RC4931`. `ImportCharacter` relays out a donor of another screen size the same way before comparing it, and new images, videos, and annotation texts are placed for the project's screen. `Capabilities.CanSetProjectSize` reports availability.

```csharp
ProjectBatchResult vertical = document.ApplyOperations(
[
    new SetProjectSizeOperation(1080, 1920, ScreenFit.Cover),
]);
```

Make a character play an expression or gesture with `AddSpeakerAction` (batch: `AddSpeakerActionOperation`). It clones the Speaker Action of `015SpeakerActions` onto a Speaker layer that holds a character, sets `Emotion` to one of the layer's `actions` (the full `pack:name`, or the name after the colon when only one pack has it) and `Loop`, and moves the `OutWeight` blend to the clip's new end. Recotte Studio copies the action list from the character model when the character is added, so the `.rsp` model is never read; `SpeakerLayerView.Actions` lists it and `TimelineEntryView.Action` reports what a Speaker Action plays. Actions may overlap one another and the layer's voices; place one with a line's start and end to give that line an expression. A layer without a character or a locked layer fails with `RC4921`, an unknown action with `RC4922`, and a range that is invalid or shorter than the 0.2-second blend-in and blend-out together with `RC4923`. `Capabilities.CanAddSpeakerAction` reports availability. Move or resize an existing Speaker Action with `MoveTimelineObject`: its `InWeight` blend stays at the start and its `OutWeight` blend moves to the new end, so a length shorter than both blends fails with `RC4923`. Moving a Speaker Voice also moves the Speaker Actions lying within it on its layer (`MoveTimelineObjectRequest.MoveActions`, default true): an action placed with the line's start and end, within 0.001 seconds, takes the new start and end, one in part of the line keeps its share of it, and one reaching outside the line stays. Every such action is checked before anything changes, so a locked or too short one fails the move with its code. Replace what it plays with `UpdateSpeakerAction` (batch: `UpdateSpeakerActionOperation`): `Action` resolves as in `AddSpeakerAction` and `Loop` sets whether it repeats; a null value is kept, and the time range and blends stay the same. A target that is not a Speaker Action, or whose `Emotion` or `Loop` is animated with keyframes, fails with `RC4926`, giving neither value with `RC4927`, and a locked object or layer with `RC4207`. `TimelineEntryCapabilities.CanUpdateAction` and `Capabilities.CanUpdateSpeakerAction` report availability.

```csharp
ProjectBatchResult expressive = document.ApplyOperations(
[
    new AddTextOnlySpeakerVoiceOperation(new LayerNameReference("話者1"), "うれしいです", new ProjectTime(1m), new ProjectTime(3m)),
    new AddSpeakerActionOperation(new LayerNameReference("話者1"), "直立(笑顔1)", new ProjectTime(1m), new ProjectTime(3m)),
]);
```

## Atomic batch editing

Installed effect discovery and clip effect add, update (including time moves), and removal are available through `EffectCatalog`,
`AddClipEffectOperation`, `UpdateClipEffectOperation`, and `RemoveClipEffectOperation`.
Targets are Video, Image, Figure, and Speaker Character clips; supported kinds are Alpha Fade, Alpha Fade Out, and Vibration.
Start is clip-relative seconds; updates preserve omitted values, curves, and unknown fields. Vibration settings are SwingWidth and cycle.
Use `GetClipEffects` to read applied effects and `Capabilities.CanEditClipEffects` to check version support.
The former fade-specific APIs were removed without compatibility aliases. Native application acceptance remains unverified, especially the inferred Vibration serialization.
See [Effects](../../Documents/RecotteStudioCore/Effects.md) for MCP examples, limits, and application verification status.

The batch API is a general-purpose Core API for CLI, GUI, MCP, and other adapters; it contains no MCP SDK types or dependencies. Operations execute in their supplied order on one private edit-session clone. The first failure stops execution, restores the clone, marks the session rollback-only, and leaves the source document and its `Revision` unchanged. A non-empty document-level batch commits exactly once only after every operation and whole-project validation succeed; an empty batch validates successfully without incrementing `Revision`.

```csharp
ProjectOperation[] operations =
[
    new UpdateSpeakerTextOperation(
        new TimelineObjectIdReference(new TimelineObjectId(1, 1000)), "updated text"),
    new MoveTimelineObjectOperation(
        new ObjectKeyReference(1000), new ProjectTime(2m), new ProjectTime(4m)),
];

ProjectBatchResult batch = document.ApplyOperations(operations);
if (!batch.Success)
    Handle(batch.FailedOperationIndex, batch.Diagnostics);
```

`ProjectBatchResult` reports operation count, zero-based failed index, per-operation and aggregate changes, diagnostics, validation, generated object/file identifiers, commit eligibility, commit state, and rollback state. `ProjectEditSession.ApplyOperations` stages a batch for an explicit caller-controlled Commit; it is accepted only once on a fresh session.

```csharp
ProjectBatchPreview preview = document.PreviewOperations(operations);
if (preview.BatchResult.Success)
    Show(preview.BatchResult.Changes, preview.EstimatedDuration);
```

Preview never changes the document or creates a file and always releases its edit lock. For generated opaque FileItem keys, preview and execution guarantee the same outcome, ordering, operation/change kinds, counts, and validation—not the same randomly allocated key text.

## Safe lookup and inspection

References never claim a stable identifier that the verified format does not contain. A layer can be referenced by current index, unique name, or linked Speaker key. Timeline objects can use `(layerIndex, objectKey)` or a project-wide unique `objectKey`. Missing and duplicate matches return `NotFound` and `Ambiguous`; the first candidate is never selected implicitly.

```csharp
LookupResult<LayerView> layer = document.FindLayer(new LayerNameReference("朗読"));
LookupResult<TimelineObjectView> item = document.FindTimelineObject(new ObjectKeyReference(1000));
ProjectSummary summary = document.GetSummary();
IReadOnlyList<TimelineEntryView> timeline = document.GetTimelineEntries();
```

Query overloads filter layers, objects, Speakers, and FileItems by their safely exposed fields. Timeline entries are ordered by start time, layer index, then in-layer index. Time containment and overlap use half-open `[start, end)` ranges. `FindEmptyRanges` reports gaps in one uniquely resolved layer. `document.Capabilities` gives granular operation availability; unsupported audio generation and general character creation are explicitly false.

## Consecutive text and batch SaveCopy

`AddTextSequence` converts text items to text-only Speaker Voice operations and applies them atomically. Each item may override `DefaultDuration`; `Gap` is added before the next item.

```csharp
AddTextSequenceResult sequence = document.AddTextSequence(new AddTextSequenceRequest(
    new LayerNameReference("朗読"),
    [new("春はあけぼの。", new ProjectTime(3m)), new("やうやう白くなりゆく山ぎは、")],
    new ProjectTime(0m), new ProjectTime(0.25m), new ProjectTime(4m)));
```

For a single edit-through-save call, Core first checks the destination, applies and validates the batch, commits it, then calls the existing verified `SaveCopy` path. Edit or validation failure creates no output. Existing destinations still require explicit `ProjectSaveOptions.AllowOverwrite`.

```csharp
ProjectBatchSaveResult result = document.ApplyOperationsAndSaveCopy(
    "Makuranosoushi.ccproj",
    [
        new AddTextOnlySpeakerVoiceOperation(new LayerNameReference("朗読"),
            "春はあけぼの。", new ProjectTime(0m), new ProjectTime(3m)),
        new AddTextOnlySpeakerVoiceOperation(new LayerNameReference("朗読"),
            "やうやう白くなりゆく山ぎは、", new ProjectTime(3m), new ProjectTime(7m)),
    ]);
```

`PreviewOperationsAndSaveCopy` evaluates the edited snapshot with the same save planner without Commit or file creation. If saving fails after a successful batch Commit, `ProjectBatchSaveResult` retains both the committed batch and `ProjectSaveFailureKind`; the loaded source file is never overwritten by this API.

## Safe saving

`SaveCopy` cannot target the loaded source. Existing destinations require `AllowOverwrite`. Both Save paths validate before writing, write UTF-8 without BOM using CRLF, reload the same-directory random temporary file, run full validation on the reloaded document, and compare all JSON semantically (object key order, formatting, line endings, and equivalent number notation are ignored; types, arrays, ordering, known data, and unknown data must match).

```csharp
ProjectSaveResult copy = document.SaveCopy("Project-copy.ccproj");
ProjectSaveResult replaced = document.Save(); // source path load only
```

`Save()` requires backup creation and unchanged-source checking. At load, `SourceFileState` records the absolute path, byte length, UTC write time, and SHA-256. Save checks all fields, so an equal-length/equal-time content change is still rejected. The SHA-256 is internal safety metadata and is never used as a Recotte `file-items[].ik`. The backup uses `Project.ccproj.yyyyMMdd-HHmmss-fff.bak`, never overwrites an existing backup, and is retained if replacement fails.

`ProjectSaveResult` contains absolute destination/backup paths, before/after validation, revision, UTC time, warnings, and external-change status. `RecotteProjectSaveException.Kind` distinguishes validation, compatibility, edit, conflict, backup, temporary write/reload/validation, semantic mismatch, replacement, and restoration failures. Cleanup failures are warnings rather than the primary failure.

Use Preview before either operation without modifying files:

```csharp
SavePreview copyPreview = document.PreviewSave("Project-copy.ccproj");
SavePreview overwritePreview = document.PreviewSave();
if (!overwritePreview.CanSave)
    foreach (ProjectDiagnostic blocker in overwritePreview.BlockingDiagnostics) Handle(blocker.Code);
```

Preview and Save share the same planning logic, but another process can change filesystem state after Preview; Save always repeats safety checks.

## Safety and limitations

All public views and diagnostic collections are immutable snapshots; mutable `JsonNode`/`JsonObject` instances are not exposed. Unknown JSON fields and ordering-sensitive arrays survive load, edit, and save. File path equality follows OS case rules and resolves existing final symbolic links where the platform supports it. It cannot provide a universal cross-platform guarantee against every hard-link, mount, network-filesystem, or time-of-check/time-of-use alias.

`RecotteProjectDocument`, `ProjectEditSession`, and their views are not thread-safe. Do not concurrently use one instance. The SDK enforces one active edit session and refuses Save/SaveCopy while it is active; it does not claim general thread safety through partial locking.

Asset registration supports only PNG images and MP4 videos. A new image or video fills the project's screen. When a PNG image is added, its `CropBounds` uses the original image width and height; when an MP4 video is added, its `CropBounds` uses the width and height of its first video track, unless that track is rotated or cannot be read, in which case the template's 1920 by 1080 is kept. File-item keys are opaque random 256-bit identifiers, not content hashes; this rule remains provisional until verified by opening and re-saving generated projects in Recotte Studio. `InspectAssets(figuresDirectory)` reports every file item with the objects referencing it and whether its stored relative and absolute paths exist; it resolves `loc` 0 against the project directory and `loc` 1 against the given figures directory, and reports any other `loc` as `Unresolved` rather than guessing its base. Not supported: audio voice generation, general character creation without a verified donor, `voice-hash` generation, arbitrary file types, general `.rsp` asset decoding, keyframe authoring, `additional-actions`, version migration, or forced unsupported-version saves. The SDK does not infer unknown Recotte Studio structures.

Diagnostic codes are the machine-readable contract; do not parse message text. See [Diagnostics](../../Documents/RecotteStudioCore/Diagnostics.md).

## Recotte Studio manual verification

Recotte Studio was not run in the automated implementation environment. On a machine with 1.8.5.0: edit text/time and add a text-only voice, SaveCopy and open it, verify display/playback, Save As from Studio and reopen, validate that file with this SDK, then repeat with backed-up `Save()` and open both the source and backup. Record the installed Studio version and outcomes; do not treat automated JSON tests as application-level verification.

## Packaging and API change

The `RecotteStudio.Core` project version follows `RecotteVersion.SupportedVersion` (currently `1.8.5.0`). NuGet normalizes the trailing `.0` in the package filename, so this version produces `RecotteStudio.Core.1.8.5.nupkg`. The package includes symbols, this README, and verified project templates embedded in the assembly. Tests, standalone samples, media, models, and backups are outside the package. The SDK includes atomic batch editing, preview, structured lookup and inspection, consecutive text placement, and edit-through-SaveCopy without changing the existing SaveCopy call shape.
