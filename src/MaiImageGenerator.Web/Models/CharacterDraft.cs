namespace MaiImageGenerator.Web.Models;

public sealed class CharacterDraft
{
    public string Id { get; init; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = string.Empty;
    public List<UploadedReference> References { get; } = [];
}

public sealed record UploadedReference(
    string ReferenceId,
    string FileName);