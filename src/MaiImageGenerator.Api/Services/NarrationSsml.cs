using System.Xml.Linq;
using MaiImageGenerator.Api.Configuration;

namespace MaiImageGenerator.Api.Services;

internal static class NarrationSsml
{
    private static readonly XNamespace Synthesis = "http://www.w3.org/2001/10/synthesis";
    private static readonly XNamespace Mstts = "http://www.w3.org/2001/mstts";

    public static string Build(NarrationUnit unit, NarrationVoice voice, string model, string locale)
    {
        var content = new List<object>();
        for (var index = 0; index < unit.Segments.Count; index++)
        {
            var segment = unit.Segments[index];
            // Spaces are actual spoken text too: SSML text nodes concatenate to the transcript.
            content.Add(new XText((index == 0 ? "" : " ") + NarrationText.RemoveControls(segment.Text)));
            content.Add(new XElement(Synthesis + "break", new XAttribute("time", segment.Kind switch
            {
                NarrationSegmentKind.Heading => "600ms",
                NarrationSegmentKind.Paragraph => "700ms",
                _ => "350ms"
            })));
        }
        object spoken = voice.Style is null ? content :
            new XElement(Mstts + "express-as", new XAttribute("style", voice.Style), content);
        return new XElement(Synthesis + "speak", new XAttribute("version", "1.0"),
            new XAttribute(XNamespace.Xmlns + "mstts", Mstts), new XAttribute(XNamespace.Xml + "lang", locale),
            new XElement(Synthesis + "voice", new XAttribute("name", $"{voice.Name}:{model}"), spoken))
            .ToString(SaveOptions.DisableFormatting);
    }
}
