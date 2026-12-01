using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace ExamHub.Infrastructure.Services;

public interface IPdfExtractorService
{
    Task<Dictionary<int, string>> ExtractTextFromStreamAsync(Stream pdfStream);
}
