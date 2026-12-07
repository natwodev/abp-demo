using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Volo.Abp;
using Volo.Abp.Content;

namespace AbpDemo.Promotions;

internal static class PromotionFile
{
    public const int MaxBytes = 5 * 1024 * 1024;

    public static async Task<MemoryStream> ReadAsync(IRemoteStreamContent file, string sizeError, CancellationToken token)
    {
        if (file.ContentLength is <= 0 or > MaxBytes)
            throw new BusinessException(sizeError);
        var result = new MemoryStream();
        try
        {
            var stream = file.GetStream();
            var buffer = new byte[64 * 1024];
            while (true)
            {
                var count = await stream.ReadAsync(buffer, token);
                if (count == 0)
                    break;
                if (result.Length + count > MaxBytes)
                    throw new BusinessException(sizeError);
                result.Write(buffer, 0, count);
            }
            if (result.Length == 0)
                throw new BusinessException(sizeError);
            result.Position = 0;
            return result;
        }
        catch
        {
            result.Dispose();
            throw;
        }
    }

    public static string ImageContentType(ReadOnlySpan<byte> bytes)
    {
        if (bytes.StartsWith(new byte[] { 0xFF, 0xD8, 0xFF }))
            return "image/jpeg";
        if (bytes.StartsWith(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }))
            return "image/png";
        if (bytes.StartsWith("GIF87a"u8) || bytes.StartsWith("GIF89a"u8))
            return "image/gif";
        if (bytes.Length >= 16 && bytes.StartsWith("RIFF"u8) && bytes[8..].StartsWith("WEBP"u8) &&
            (bytes[12..].StartsWith("VP8 "u8) || bytes[12..].StartsWith("VP8L"u8) || bytes[12..].StartsWith("VP8X"u8)))
            return "image/webp";
        throw new BusinessException(PromotionErrorCodes.ImageType);
    }
}
