using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using UglyToad.PdfPig;

namespace ExamHub.Infrastructure.Services;

public class PdfExtractorService : IPdfExtractorService
{
    public async Task<Dictionary<int, string>> ExtractTextFromStreamAsync(Stream pdfStream)
    {
        var result = new Dictionary<int, string>();

        using var document = PdfDocument.Open(pdfStream);

        foreach (var page in document.GetPages())
        {
            var textBuilder = new StringBuilder();
            var words = page.GetWords();

            UglyToad.PdfPig.Content.Word? lastWord = null;
            foreach (var word in words)
            {
                if (lastWord != null)
                {
                    if (System.Math.Abs(word.BoundingBox.Bottom - lastWord.BoundingBox.Bottom) > 3.0)
                    {
                        textBuilder.AppendLine();
                    }
                    else
                    {
                        textBuilder.Append(' ');
                    }
                }
                textBuilder.Append(word.Text);
                lastWord = word;
            }

            result[page.Number] = textBuilder.ToString().Trim();
        }

        return result;
    }
}
