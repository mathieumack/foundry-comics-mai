namespace MaiImageGenerator.Web.Models;

public sealed record BoardLetteringWorkspace(
    int SchemaVersion, int Rows, int Columns, IReadOnlyList<BoardLetteringPanel> Panels,
    BoardLetteringLayer? Layer, BoardLetteringImportStatus ImportStatus, IReadOnlyList<BoardLetteringBlock> ImportBlocks);

public sealed record BoardLetteringPanel(
    int Number, Guid? PanelId, BoardTemplateSlot Slot, IReadOnlyList<BoardLetteringSpeaker> Speakers);

public sealed record BoardLetteringSpeaker(string Id, string Name);
public enum BoardLetteringImportStatus { Unavailable, Empty, Ready, ExceedsLimits }

public sealed record BoardPreview(string DataUrl, IReadOnlyList<string> LetteringWarnings);

public sealed record BoardLetteringLayer(int SchemaVersion, int Revision, IReadOnlyList<BoardLetteringBlock> Blocks)
{
    public const int CurrentSchemaVersion = 1;
    public const int MaxBlocks = 64;
    public const int MaxBlocksPerPanel = 16;
    public const int MaxTextLength = 2000;
    public const int MaxTotalTextLength = 16000;
    public const int PanelUnits = 1000;
    public const int MinFontSize = 10;
    public const int MaxFontSize = 150;
}

public sealed record SaveBoardLetteringRequest(int SchemaVersion, int ExpectedRevision, IReadOnlyList<BoardLetteringBlock> Blocks);

public sealed record BoardLetteringBlock(
    Guid Id, int PanelNumber, Guid? PanelId, int Order, LetteringKind Kind, string Text,
    LetteringBox Box, LetteringFont Font, int FontSize, LetteringSpeakerAnchor? Anchor);

public enum LetteringKind { Speech, Caption }
public enum LetteringFont { SansSerif, Serif }

public sealed record LetteringBox(int X, int Y, int Width, int Height)
{
    public bool FitsPanel() =>
        X is >= 0 and < BoardLetteringLayer.PanelUnits && Y is >= 0 and < BoardLetteringLayer.PanelUnits &&
        Width > 0 && Width <= BoardLetteringLayer.PanelUnits - X &&
        Height > 0 && Height <= BoardLetteringLayer.PanelUnits - Y;
}

public sealed record LetteringSpeakerAnchor(string SpeakerId, int X, int Y);
