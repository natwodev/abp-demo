using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using AbpDemo.Promotions;
using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using Volo.Abp;
using Volo.Abp.Authorization;
using Volo.Abp.BlobStoring;
using Volo.Abp.BlobStoring.Database;
using Volo.Abp.Content;
using Volo.Abp.Domain.Entities;
using Volo.Abp.Domain.Repositories;
using Volo.Abp.EntityFrameworkCore;
using Xunit;
using Permission = AbpDemo.Permissions.AbpDemoPermissions.Promotions;

namespace AbpDemo.EntityFrameworkCore.Promotions;

public partial class TcT3
{
    // Complete 2×2 images with red pixels, plus a blue PNG for the duplicate-name test.
    private const string RedJpeg = "/9j/4AAQSkZJRgABAQAAAQABAAD/2wBDAAgGBgcGBQgHBwcJCQgKDBQNDAsLDBkSEw8UHRofHh0aHBwgJC4nICIsIxwcKDcpLDAxNDQ0Hyc5PTgyPC4zNDL/2wBDAQkJCQwLDBgNDRgyIRwhMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjIyMjL/wAARCAACAAIDASIAAhEBAxEB/8QAFQABAQAAAAAAAAAAAAAAAAAAAAb/xAAUEAEAAAAAAAAAAAAAAAAAAAAA/8QAFQEBAQAAAAAAAAAAAAAAAAAABgf/xAAUEQEAAAAAAAAAAAAAAAAAAAAA/9oADAMBAAIRAxEAPwCLAGVxf//Z";
    private const string RedPng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFklEQVR42mP8z8DAwMDAxMDAwMDAAAANHQEDaB7T3gAAAABJRU5ErkJggg==";
    private const string BluePng = "iVBORw0KGgoAAAANSUhEUgAAAAIAAAACCAIAAAD91JpzAAAAFklEQVR42mNkYPjPwMDAxMDAwMDAAAALHwEDmlnfSQAAAABJRU5ErkJggg==";
    private const string RedWebp = "UklGRjwAAABXRUJQVlA4IDAAAADQAQCdASoCAAIAAUAmJaACdLoB+AADsAD+8ut//NgVzXPv9//S4P0uD9Lg/9KQAAA=";
    private const string RedGif = "R0lGODdhAgACAIEAAP8AAAAAAAAAAAAAACwAAAAAAgACAAAIBgABCAQQEAA7";

    [Theory]
    [InlineData("T3-163", "qua.jpg", "image/jpeg", "image/jpeg", RedJpeg)]
    [InlineData("T3-164", "qua.png", "image/png", "image/png", RedPng)]
    [InlineData("T3-165", "qua.webp", "image/webp", "image/webp", RedWebp)]
    [InlineData("T3-166", "qua.gif", "image/gif", "image/gif", RedGif)]
    [InlineData("T3-167", "qua.jpg", "image/jpeg", "image/png", RedPng)]
    public async Task T3_Image_type_and_content_are_determined_by_bytes(
        string tc, string filename, string declaredType, string expectedType, string base64)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft(tc));
        var bytes = Convert.FromBase64String(base64);
        var upload = await UploadAsync(program.Id, bytes, filename, declaredType);
        var metadata = Assert.Single(await Images.GetListAsync(program.Id));
        Assert.Equal((upload.Id, expectedType, (long)bytes.Length), (metadata.Id, metadata.ContentType, metadata.Size));
        var content = await ReadImageAsync(program.Id, metadata.Id);
        Assert.Equal(expectedType, content.Type);
        Assert.Equal(bytes, content.Bytes);
    }

    [Theory]
    [InlineData("T3-168", "qa.jpg", "image/jpeg", "Ảnh thử", PromotionErrorCodes.ImageType)]
    [InlineData("T3-169", "icon.png", "image/png", "<svg xmlns=\"http://www.w3.org/2000/svg\"><rect width=\"1\" height=\"1\"/></svg>", PromotionErrorCodes.ImageType)]
    [InlineData("T3-170", "rong.png", "image/png", "", PromotionErrorCodes.ImageSize)]
    public async Task T3_Invalid_image_creates_neither_metadata_nor_blob(
        string tc, string filename, string declaredType, string content, string code)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft(tc));
        var before = await BlobCountAsync();
        var error = await Assert.ThrowsAsync<BusinessException>(() =>
            UploadAsync(program.Id, Encoding.UTF8.GetBytes(content), filename, declaredType));
        Assert.Equal(code, error.Code);
        Assert.Empty(await Images.GetListAsync(program.Id));
        Assert.Equal(before, await BlobCountAsync());
    }

    [Theory]
    [InlineData("T3-171", 5_242_879, true)]
    [InlineData("T3-172", 5_242_880, true)]
    [InlineData("T3-173", 5_242_881, false)]
    public async Task T3_Real_PNG_has_inclusive_five_MiB_boundary(string tc, int size, bool accepted)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft(tc));
        var bytes = PaddedPng(size);
        if (accepted)
        {
            await UploadAsync(program.Id, bytes);
            Assert.Equal(size, Assert.Single(await Images.GetListAsync(program.Id)).Size);
        }
        else
        {
            var before = await BlobCountAsync();
            var error = await Assert.ThrowsAsync<BusinessException>(() => UploadAsync(program.Id, bytes));
            Assert.Equal(PromotionErrorCodes.ImageSize, error.Code);
            Assert.Empty(await Images.GetListAsync(program.Id));
            Assert.Equal(before, await BlobCountAsync());
        }
    }

    [Fact]
    public async Task T3_175_Eleventh_image_is_rejected_and_existing_blobs_remain()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft("T3-175"));
        var before = await BlobCountAsync();
        for (var index = 1; index <= 10; index++)
            await UploadPngAsync(program.Id, $"qua-{index}.png");

        var error = await Assert.ThrowsAsync<BusinessException>(() => UploadPngAsync(program.Id, "qua-11.png"));
        Assert.Equal(PromotionErrorCodes.ImageLimit, error.Code);
        var saved = await Images.GetListAsync(program.Id);
        Assert.Equal(10, saved.Count);
        Assert.Equal(Enumerable.Range(1, 10), saved.Select(x => x.SortOrder));
        Assert.Equal(before + 10, await BlobCountAsync());
        foreach (var image in saved)
            Assert.Equal(Convert.FromBase64String(RedPng), (await ReadImageAsync(program.Id, image.Id)).Bytes);
    }

    [Fact]
    public async Task T3_178_Same_filename_keeps_separate_blobs_and_content()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft("T3-178"));
        var red = Convert.FromBase64String(RedPng);
        var blue = Convert.FromBase64String(BluePng);
        var first = await UploadAsync(program.Id, red);
        var second = await UploadAsync(program.Id, blue);

        Assert.NotEqual(first.Id, second.Id);
        var saved = await Images.GetListAsync(program.Id);
        Assert.Equal(2, saved.Count);
        Assert.All(saved, image => Assert.Equal("qua.png", image.FileName));
        Assert.NotEqual(await BlobNameAsync(first.Id), await BlobNameAsync(second.Id));
        Assert.Equal(red, (await ReadImageAsync(program.Id, first.Id)).Bytes);
        Assert.Equal(blue, (await ReadImageAsync(program.Id, second.Id)).Bytes);
    }

    [Theory]
    [InlineData("T3-185", PromotionStatus.PendingApproval, false)]
    [InlineData("T3-186", PromotionStatus.PendingApproval, true)]
    [InlineData("T3-187", PromotionStatus.Completed, false)]
    [InlineData("T3-188", PromotionStatus.Completed, true)]
    [InlineData("T3-189", PromotionStatus.Cancelled, false)]
    [InlineData("T3-190", PromotionStatus.Cancelled, true)]
    public async Task T3_Locked_program_rejects_image_changes(string tc, PromotionStatus status, bool delete)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await Programs.CreateAsync(Draft(tc));
        var original = await UploadPngAsync(draft.Id);
        await MoveToAsync(draft, status);

        var error = await Assert.ThrowsAsync<BusinessException>(() => delete
            ? Images.DeleteAsync(draft.Id, original.Id)
            : UploadPngAsync(draft.Id, "another.png"));
        Assert.Equal(PromotionErrorCodes.PromotionOpenRequired, error.Code);
        Assert.Equal(original, Assert.Single(await Images.GetListAsync(draft.Id)));
        if (delete)
            Assert.Equal(Convert.FromBase64String(RedPng), (await ReadImageAsync(draft.Id, original.Id)).Bytes);
    }

    [Theory]
    [InlineData("T3-192", false)]
    [InlineData("T3-193", true)]
    public async Task T3_Image_changes_require_update_permission(string tc, bool delete)
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await Programs.CreateAsync(Draft(tc));
        var existing = delete ? await UploadPngAsync(draft.Id) : null;
        var blobCount = await BlobCountAsync();
        var username = tc.ToLowerInvariant();
        await CreateActorAsync(username);

        using (Principal.Change(await GetPrincipalAsync(username)))
        {
            await VerifyPermissionAsync(Permission.Default, true);
            await VerifyPermissionAsync(Permission.Update, false);
            await Assert.ThrowsAsync<AbpAuthorizationException>(() => delete
                ? Images.DeleteAsync(draft.Id, existing!.Id)
                : UploadPngAsync(draft.Id));
        }

        Assert.Equal(blobCount, await BlobCountAsync());
        var saved = await Images.GetListAsync(draft.Id);
        if (existing is not null)
        {
            Assert.Equal(existing, Assert.Single(saved));
            Assert.Equal(Convert.FromBase64String(RedPng), (await ReadImageAsync(draft.Id, existing.Id)).Bytes);
        }
        else
            Assert.Empty(saved);
    }

    [Fact]
    public async Task T3_196_Image_content_requires_matching_program_and_image_ids()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var a = await Programs.CreateAsync(Draft("T3-196-A"));
        var b = await Programs.CreateAsync(Draft("T3-196-B"));
        var photo = await UploadPngAsync(b.Id);
        await Assert.ThrowsAsync<EntityNotFoundException>(() => Images.GetContentAsync(a.Id, photo.Id));
        Assert.Equal(Convert.FromBase64String(RedPng), (await ReadImageAsync(b.Id, photo.Id)).Bytes);
    }

    [Fact]
    public async Task T3_197_Deleting_program_removes_image_metadata_and_blob()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var program = await Programs.CreateAsync(Draft("T3-197"));
        var photo = await UploadPngAsync(program.Id);
        var blob = await BlobNameAsync(photo.Id);
        await Programs.DeleteAsync(program.Id, program.ConcurrencyStamp!);

        await Assert.ThrowsAsync<EntityNotFoundException<PromotionProgram>>(() => Programs.GetAsync(program.Id));
        await WithUnitOfWorkAsync(async () =>
        {
            Assert.False(await Repository<PromotionImage>().AnyAsync(x => x.ProgramId == program.Id));
            Assert.Null(await GetRequiredService<IBlobContainer<PromotionImageContainer>>().GetOrNullAsync(blob));
        });
    }

    [Fact]
    public async Task T3_199_Export_workbook_has_business_data_without_attached_images()
    {
        using var admin = Principal.Change(await GetPrincipalAsync());
        var draft = await Programs.CreateAsync(Draft("T3-199"));
        await UploadPngAsync(draft.Id, "anh-dinh-kem-T3.png");
        using var export = await Excel.ExportOneAsync(draft.Id);
        using var copy = new MemoryStream();
        await export.GetStream().CopyToAsync(copy);
        copy.Position = 0;
        using (var book = new XLWorkbook(copy))
        {
            Assert.Equal(draft.Code, Assert.Single(ProgramCodes(book)));
            Assert.DoesNotContain(book.Worksheets, x => x.Name.Contains("Ảnh", StringComparison.OrdinalIgnoreCase));
            Assert.DoesNotContain(book.Worksheet(ProgramSheet).Row(2).CellsUsed(),
                x => x.GetString().Contains("Ảnh", StringComparison.OrdinalIgnoreCase));
        }

        copy.Position = 0;
        using var zip = new ZipArchive(copy, ZipArchiveMode.Read);
        Assert.DoesNotContain(zip.Entries, x => x.FullName.StartsWith("xl/media/", StringComparison.OrdinalIgnoreCase));
    }

    private Task<PromotionImageDto> UploadPngAsync(Guid id, string filename = "qua.png") =>
        UploadAsync(id, Convert.FromBase64String(RedPng), filename);

    private async Task<PromotionImageDto> UploadAsync(Guid id, byte[] bytes, string filename = "qua.png", string type = "image/png")
    {
        using var file = new RemoteStreamContent(new MemoryStream(bytes), filename, type);
        return await Images.UploadAsync(id, file);
    }

    private async Task<(string? Type, byte[] Bytes)> ReadImageAsync(Guid programId, Guid imageId)
    {
        using var content = await Images.GetContentAsync(programId, imageId);
        using var stream = new MemoryStream();
        await content.GetStream().CopyToAsync(stream);
        return (content.ContentType, stream.ToArray());
    }

    private Task<string> BlobNameAsync(Guid imageId) => WithUnitOfWorkAsync(async () =>
        (await Repository<PromotionImage>().GetAsync(imageId)).BlobName);

    private Task<int> BlobCountAsync() => WithUnitOfWorkAsync(async () =>
    {
        var db = await GetRequiredService<IDbContextProvider<AbpDemoDbContext>>().GetDbContextAsync();
        return await db.Set<DatabaseBlob>().CountAsync();
    });

    private static byte[] PaddedPng(int size)
    {
        const int chunkOverhead = 12;
        var original = Convert.FromBase64String(RedPng);
        var extra = size - original.Length - chunkOverhead;
        var result = new byte[size];
        original.AsSpan(0, original.Length - chunkOverhead).CopyTo(result);
        var chunk = result.AsSpan(original.Length - chunkOverhead, extra + chunkOverhead);

        // A private ancillary chunk with a valid CRC keeps the PNG decodable at the exact target size.
        BinaryPrimitives.WriteInt32BigEndian(chunk, extra);
        "teSt"u8.CopyTo(chunk[4..]);
        var crc = uint.MaxValue;
        foreach (var item in chunk.Slice(4, extra + 4))
        {
            crc ^= item;
            for (var bit = 0; bit < 8; bit++)
                crc = (crc >> 1) ^ ((crc & 1) == 0 ? 0 : 0xedb88320u);
        }
        BinaryPrimitives.WriteUInt32BigEndian(chunk[^4..], ~crc);
        original.AsSpan(^chunkOverhead).CopyTo(result.AsSpan(^chunkOverhead));
        return result;
    }
}
