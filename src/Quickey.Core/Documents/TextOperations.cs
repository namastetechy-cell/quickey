using System.Text;
using DocumentFormat.OpenXml;
using DocumentFormat.OpenXml.Packaging;
using DocumentFormat.OpenXml.Wordprocessing;
using PdfSharp.Drawing;
using PdfSharp.Fonts;
using PdfSharp.Pdf;
using Quickey.Core.Operations;
using WordText = DocumentFormat.OpenXml.Wordprocessing.Text;

namespace Quickey.Core.Documents;

/// <summary>Plain text files (.txt, .md, .log) to PDF and Word, without Office.</summary>
public static class TextOperations
{
    public static IEnumerable<IOperation> All()
    {
        yield return new TextToPdfOperation();
        yield return new TextToWordOperation();
    }

    /// <summary>
    /// Reads a text file whatever Notepad saved it as: a byte-order mark picks UTF-8 or UTF-16;
    /// without one, valid UTF-8 is UTF-8 and anything else is read as Latin-1 (old ANSI files).
    /// </summary>
    public static string ReadText(string path)
    {
        var bytes = File.ReadAllBytes(path);
        if (bytes.Length >= 2 && (bytes[0] == 0xFF && bytes[1] == 0xFE || bytes[0] == 0xFE && bytes[1] == 0xFF)
            || bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
        {
            using var reader = new StreamReader(new MemoryStream(bytes), detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        try
        {
            return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(bytes);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.Latin1.GetString(bytes);
        }
    }

    public static string[] ReadLines(string path) =>
        ReadText(path).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\t", "    ").Split('\n');
}

/// <summary>
/// Text → PDF on A4 in a monospaced font (like Notepad prints), so columns and indentation in
/// logs, code and lists stay lined up. Long lines wrap at word boundaries.
/// </summary>
public sealed class TextToPdfOperation : PerFileOperation
{
    private const double FontSize = 10;
    private const double Margin = 56; // about 2 cm

    public override string Id => "text.to.pdf";
    public override string Label => "PDF";
    public override string Glyph => Glyphs.Pdf;
    public override OperationCategory Category => OperationCategory.Convert;

    public override bool AppliesTo(IReadOnlyList<string> files) => FileKinds.All(files, FileKind.Text);

    protected override IEnumerable<string> ProcessFile(string file, OperationContext context, CancellationToken cancellationToken)
    {
        TextFonts.EnsureRegistered();
        var lines = TextOperations.ReadLines(file);
        var output = context.OutputPathFor(file, ".pdf");

        using var document = new PdfDocument();
        document.Info.Title = Path.GetFileNameWithoutExtension(file);
        var font = new XFont(TextFonts.Family, FontSize, XFontStyleEx.Regular, new XPdfFontOptions(PdfFontEncoding.Unicode));
        var lineHeight = font.GetHeight() * 1.15;

        PdfPage? page = null;
        XGraphics? graphics = null;
        double y = 0, width = 0, bottom = 0;
        void NewPage()
        {
            graphics?.Dispose();
            page = document.AddPage();
            page.Size = PdfSharp.PageSize.A4;
            graphics = XGraphics.FromPdfPage(page);
            width = page.Width.Point - 2 * Margin;
            bottom = page.Height.Point - Margin;
            y = Margin;
        }

        NewPage();
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            foreach (var piece in Wrap(line.TrimEnd(), text => graphics!.MeasureString(text, font).Width, width))
            {
                if (y + lineHeight > bottom)
                    NewPage();
                if (piece.Length > 0)
                    graphics!.DrawString(piece, font, XBrushes.Black, new XRect(Margin, y, width, lineHeight), XStringFormats.TopLeft);
                y += lineHeight;
            }
        }
        graphics?.Dispose();
        document.Save(output);
        return [output];
    }

    /// <summary>Splits a line into pieces that fit <paramref name="width"/>, breaking after spaces where possible.</summary>
    public static IEnumerable<string> Wrap(string line, Func<string, double> measure, double width)
    {
        if (line.Length == 0 || measure(line) <= width)
        {
            yield return line;
            yield break;
        }
        var rest = line;
        while (rest.Length > 0)
        {
            if (measure(rest) <= width)
            {
                yield return rest;
                yield break;
            }
            // Longest prefix that fits (at least one character, so nothing loops forever).
            int lo = 1, hi = rest.Length;
            while (lo < hi)
            {
                var mid = (lo + hi + 1) / 2;
                if (measure(rest[..mid]) <= width) lo = mid; else hi = mid - 1;
            }
            var cut = lo;
            var space = rest.LastIndexOf(' ', Math.Min(cut, rest.Length - 1));
            if (space > 0 && space >= cut / 2)
                cut = space + 1;
            yield return rest[..cut].TrimEnd();
            rest = rest[cut..];
        }
    }
}

/// <summary>Text → Word: one paragraph per line, blank lines kept, so it opens ready to edit.</summary>
public sealed class TextToWordOperation : PerFileOperation
{
    public override string Id => "text.to.docx";
    public override string Label => "Word";
    public override string Glyph => Glyphs.Document;
    public override OperationCategory Category => OperationCategory.Convert;

    public override bool AppliesTo(IReadOnlyList<string> files) => FileKinds.All(files, FileKind.Text);

    protected override IEnumerable<string> ProcessFile(string file, OperationContext context, CancellationToken cancellationToken)
    {
        var lines = TextOperations.ReadLines(file);
        var output = context.OutputPathFor(file, ".docx");
        using var document = WordprocessingDocument.Create(output, WordprocessingDocumentType.Document);
        var main = document.AddMainDocumentPart();
        var body = new Body();
        main.Document = new Document(body);
        WordDefaults.Apply(main);
        foreach (var line in lines)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var text = line.TrimEnd();
            body.Append(text.Length == 0
                ? new Paragraph()
                : new Paragraph(new Run(new WordText(text) { Space = SpaceProcessingModeValues.Preserve })));
        }
        body.Append(new SectionProperties(
            new PageSize { Width = 11906U, Height = 16838U }, // A4
            new PageMargin { Top = 1134, Bottom = 1134, Left = 1134U, Right = 1134U, Header = 567U, Footer = 567U, Gutter = 0U }));
        return [output];
    }
}

/// <summary>
/// PDFsharp needs to be told where fonts are. Uses the first monospaced font found: Consolas or
/// Courier New on Windows, DejaVu Sans Mono or Liberation Mono elsewhere (tests run on Linux).
/// </summary>
internal sealed class TextFonts : IFontResolver
{
    public const string Family = "MorfPop Mono";
    private static readonly object Gate = new();
    private static byte[]? _font;

    private static IEnumerable<string> Candidates()
    {
        var windows = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
        if (!string.IsNullOrEmpty(windows))
        {
            yield return Path.Combine(windows, "consola.ttf");
            yield return Path.Combine(windows, "cour.ttf");
        }
        yield return "/usr/share/fonts/truetype/dejavu/DejaVuSansMono.ttf";
        yield return "/usr/share/fonts/truetype/liberation/LiberationMono-Regular.ttf";
        yield return "/usr/share/fonts/TTF/DejaVuSansMono.ttf";
        yield return "/System/Library/Fonts/Menlo.ttc";
    }

    public static void EnsureRegistered()
    {
        lock (Gate)
        {
            if (_font is not null)
                return;
            var path = Candidates().FirstOrDefault(File.Exists)
                ?? throw new InvalidOperationException("No monospaced font found to write the PDF with.");
            _font = File.ReadAllBytes(path);
            if (GlobalFontSettings.FontResolver is null)
                GlobalFontSettings.FontResolver = new TextFonts();
        }
    }

    public FontResolverInfo? ResolveTypeface(string familyName, bool bold, bool italic) =>
        new(Family, bold, italic);

    public byte[]? GetFont(string faceName) => _font;
}
