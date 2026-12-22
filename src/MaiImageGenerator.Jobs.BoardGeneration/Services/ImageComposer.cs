using MaiImageGenerator.Api.Configuration;
using MaiImageGenerator.Imaging;
using MaiImageGenerator.Shared.Data.Entities;
using Microsoft.Extensions.Options;

namespace MaiImageGenerator.Jobs.BoardGeneration.Services;

public sealed class ImageComposer(IOptions<FoundryOptions> options)
{
    private readonly SkiaImageComposer _composer = new(options.Value.ImageSize);

    public Task<byte[]> BuildReferenceSheetAsync(IReadOnlyList<Stream> references, CancellationToken cancellationToken) =>
        _composer.BuildReferenceSheetAsync(references, cancellationToken);

    public Task<byte[]> BuildBoardAsync(
        string title,
        IReadOnlyList<byte[]?> panelBytes,
        BoardTemplate template,
        CancellationToken cancellationToken) =>
        _composer.BuildBoardAsync(title, panelBytes, template, cancellationToken);

    public Task<byte[]> BuildBoardAsync(
        string title,
        IReadOnlyList<byte[]?> panelBytes,
        BoardTemplateDefinition layout,
        CancellationToken cancellationToken) =>
        _composer.BuildBoardAsync(title, panelBytes, layout, cancellationToken);
}
