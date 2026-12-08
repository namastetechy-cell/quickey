using System.Text;
using DocumentFormat.OpenXml.Packaging;
using Quickey.Core.Documents;
using Quickey.Core.Operations;

namespace Quickey.Core.Tests;

public class TextOperationTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly OperationRegistry _registry = OperationRegistry.CreateDefault();
    private readonly OperationContext _context = new();

    public void Dispose() => _temp.Dispose();

    private string Write(string name, string text, Encoding? encoding = null)
    {
        var path = _temp.File(name);
        File.WriteAllText(path, text, encoding ?? new UTF8Encoding(false));
        return path;
    }

    [Fact]
    public void Text_files_get_pdf_and_word_on_the_wheel()
    {
        var file = Write("notes.txt", "hi");
        var ids = _registry.For(OperationCategory.Convert, [file]).Select(o => o.Id).ToList();
        Assert.Contains("text.to.pdf", ids);
        Assert.Contains("text.to.docx", ids);
    }

    [Fact]
    public async Task Text_becomes_a_pdf_with_the_same_words_over_several_pages()
    {
        var lines = Enumerable.Range(1, 150).Select(i => $"Line number {i} of the shopping list");
        var file = Write("notes.txt", string.Join("\r\n", lines));

        var result = await _registry.Find("text.to.pdf")!.RunAsync([file], _context, CancellationToken.None);

        var output = Assert.Single(result.Outputs);
        Assert.Equal(_temp.File("notes.pdf"), output);
        using var pdf = UglyToad.PdfPig.PdfDocument.Open(output);
        Assert.True(pdf.NumberOfPages >= 2);
        var text = string.Concat(pdf.GetPages().Select(p => p.Text));
        Assert.Contains("Line number 1 of", text);
        Assert.Contains("Line number 150 of", text);
    }

    [Fact]
    public async Task Text_becomes_a_word_document_line_by_line()
    {
        var file = Write("notes.txt", "First line\n\nThird line\twith a tab");

        var result = await _registry.Find("text.to.docx")!.RunAsync([file], _context, CancellationToken.None);

        using var doc = WordprocessingDocument.Open(Assert.Single(result.Outputs), false);
        var paragraphs = doc.MainDocumentPart!.Document!.Body!.Elements<DocumentFormat.OpenXml.Wordprocessing.Paragraph>().Select(p => p.InnerText).ToList();
        Assert.Equal(new[] { "First line", "", "Third line    with a tab" }, paragraphs);
    }

    [Fact]
    public void Reads_utf16_and_old_ansi_files()
    {
        Assert.Equal("héllo", TextOperations.ReadText(Write("a.txt", "héllo", Encoding.Unicode)));
        Assert.Equal("héllo", TextOperations.ReadText(Write("b.txt", "héllo", Encoding.Latin1)));
        Assert.Equal("नमस्ते", TextOperations.ReadText(Write("c.txt", "नमस्ते")));
    }

    [Fact]
    public void Long_lines_wrap_at_spaces_and_long_words_still_break()
    {
        double Measure(string s) => s.Length;
        Assert.Equal(new[] { "aaa bbb", "ccc" }, TextToPdfOperation.Wrap("aaa bbb ccc", Measure, 8));
        Assert.Equal(new[] { "abcde", "fghij", "k" }, TextToPdfOperation.Wrap("abcdefghijk", Measure, 5));
    }
}
