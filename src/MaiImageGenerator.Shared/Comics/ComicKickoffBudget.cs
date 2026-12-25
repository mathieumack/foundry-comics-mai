using System.Text;
using System.Text.Json;

namespace MaiImageGenerator.Shared.Comics;

public static class ComicKickoffBudget
{
    public const int MaxIdeaLength = 10_000;
    public const int MaxSerializedBytes = 32 * 1024;
    public const string SizeError = "The preparation brief and project context are too long.";

    public static int Measure<T>(T input) =>
        Encoding.UTF8.GetByteCount(JsonSerializer.Serialize(input, JsonSerializerOptions.Web));
}
