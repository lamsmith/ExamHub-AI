namespace ExamHub.Web.Models;

public static class AudioUploadValidator
{
    public static readonly Dictionary<string, string> AllowedExtensionsToMime = new(StringComparer.OrdinalIgnoreCase)
    {
        [".webm"] = "audio/webm",
        [".mp3"] = "audio/mpeg",
        [".wav"] = "audio/wav",
        [".ogg"] = "audio/ogg",
        [".m4a"] = "audio/mp4"
    };

    public static async Task<(bool IsValid, string? ErrorMessage, string NormalizedExt, string SafeContentType)> ValidateAsync(
        IFormFile? file,
        long maxBytes,
        CancellationToken ct)
    {
        if (file == null || file.Length == 0)
        {
            return (false, "No audio file provided.", string.Empty, string.Empty);
        }

        if (file.Length > maxBytes)
        {
            return (false, $"Audio file exceeds the {maxBytes / (1024 * 1024)} MB maximum size limit.", string.Empty, string.Empty);
        }

        var ext = Path.GetExtension(file.FileName);
        if (string.IsNullOrWhiteSpace(ext) || !AllowedExtensionsToMime.TryGetValue(ext, out var safeMime))
        {
            return (false, "Unsupported audio format. Allowed: .webm, .mp3, .wav, .ogg, .m4a.", string.Empty, string.Empty);
        }

        if (!string.IsNullOrWhiteSpace(file.ContentType) &&
            !file.ContentType.StartsWith("audio/", StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(file.ContentType, "application/octet-stream", StringComparison.OrdinalIgnoreCase))
        {
            return (false, "Invalid MIME content type for audio upload.", string.Empty, string.Empty);
        }

        // Magic-byte signature check
        var header = new byte[12];
        await using var stream = file.OpenReadStream();
        var bytesRead = await stream.ReadAsync(header.AsMemory(0, header.Length), ct);
        if (bytesRead < 4 || !MatchesAudioMagicBytes(ext, header, bytesRead))
        {
            return (false, "File contents do not match a valid audio header signature.", string.Empty, string.Empty);
        }

        return (true, null, ext.ToLowerInvariant(), safeMime);
    }

    private static bool MatchesAudioMagicBytes(string ext, byte[] h, int len)
    {
        return ext.ToLowerInvariant() switch
        {
            // EBML / WebM / Matroska: 1A 45 DF A3
            ".webm" => len >= 4 && h[0] == 0x1A && h[1] == 0x45 && h[2] == 0xDF && h[3] == 0xA3,
            // MP3: "ID3" or MPEG frame sync (0xFF followed by 0xE0 mask)
            ".mp3" => (len >= 3 && h[0] == 'I' && h[1] == 'D' && h[2] == '3') || (len >= 2 && h[0] == 0xFF && (h[1] & 0xE0) == 0xE0),
            // WAV: "RIFF....WAVE"
            ".wav" => len >= 12 && h[0] == 'R' && h[1] == 'I' && h[2] == 'F' && h[3] == 'F'
                      && h[8] == 'W' && h[9] == 'A' && h[10] == 'V' && h[11] == 'E',
            // OGG: "OggS"
            ".ogg" => len >= 4 && h[0] == 'O' && h[1] == 'g' && h[2] == 'g' && h[3] == 'S',
            // M4A / MP4 container: "ftyp" at offset 4
            ".m4a" => len >= 8 && h[4] == 'f' && h[5] == 't' && h[6] == 'y' && h[7] == 'p',
            _ => false
        };
    }
}
