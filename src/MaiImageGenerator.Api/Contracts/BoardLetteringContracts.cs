using System.Text.Json.Serialization;
using MaiImageGenerator.Shared.Comics;
using MaiImageGenerator.Shared.Data.Entities;

namespace MaiImageGenerator.Api.Contracts;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveBoardLetteringRequest(
    [property: JsonRequired] int SchemaVersion,
    [property: JsonRequired] int ExpectedRevision,
    IReadOnlyList<BoardLetteringBlock> Blocks);

public sealed record BoardLetteringWorkspace(
    int SchemaVersion, int Rows, int Columns, IReadOnlyList<BoardLetteringPanel> Panels,
    BoardLetteringLayer? Layer, BoardLetteringImportStatus ImportStatus,
    IReadOnlyList<BoardLetteringBlock> ImportBlocks);

public sealed record BoardLetteringPanel(
    int Number, Guid? PanelId, BoardTemplateSlot Slot, IReadOnlyList<BoardLetteringSpeaker> Speakers,
    ComicStoryboardTextArea? TextSafeArea = null);

public sealed record BoardLetteringSpeaker(string Id, string Name);

public enum BoardLetteringImportStatus { Unavailable, Empty, Ready, ExceedsLimits }
