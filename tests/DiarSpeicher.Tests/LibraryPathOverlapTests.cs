using DiarSpeicher.Core.Domain.Catalog;
using DiarSpeicher.Core.Domain.Models;
using DiarSpeicher.Infrastructure.Background;
using DiarSpeicher.Infrastructure.Catalog;
using DiarSpeicher.Infrastructure.Filesystem.Processors;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;

namespace DiarSpeicher.Tests;

public sealed class LibraryPathOverlapTests : IDisposable
{
    private static readonly AuthUser Owner = new() { Id = "admin", Username = "admin", IsServerOwner = true };

    private readonly TestSqliteDatabase _db;
    private readonly string _tempDir;
    private readonly DiarSpeicherService _service;

    public LibraryPathOverlapTests()
    {
        _db = new TestSqliteDatabase();
        _tempDir = Path.Combine(Path.GetTempPath(), $"diar_overlap_test_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempDir);
        _service = new DiarSpeicherService(
            _db.Factory, new CompositeBookProcessor([new ZipBookProcessor()]), new ScannerQueue(),
            NullLogger<DiarSpeicherService>.Instance, TestStorageOptions.Default(), TestReadingProgress.For(_db.Factory),
            TestLibraryRoots.Allowing(_tempDir));
    }

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_tempDir))
        {
            try
            {
                Directory.Delete(_tempDir, true);
            }
            catch (IOException)
            {
            }
        }

        GC.SuppressFinalize(this);
    }

    private Task<DiarSpeicherLibraryDto?> CreateAsync(string name, string relative) =>
        _service.CreateLibraryAsync(Owner, new DiarSpeicherCreateLibraryInput { Name = name, Path = Path.Combine(_tempDir, relative) });

    [Fact]
    public async Task CreateLibraryAsync_RejectsTheSameFolderUnderAnotherName()
    {
        await CreateAsync("Gushing Over Magical Girls", "Gushing");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAsync("Mahou Shoujo", "Gushing"));

        Assert.Equal("Esa carpeta ya es la biblioteca \"Gushing Over Magical Girls\".", error.Message);
    }

    [Fact]
    public async Task CreateLibraryAsync_RejectsAFolderInsideAnotherLibrary()
    {
        await CreateAsync("Manga", "Manga");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAsync("Seinen", Path.Combine("Manga", "Seinen")));

        Assert.Equal("Esa carpeta esta dentro de la biblioteca \"Manga\".", error.Message);
    }

    [Fact]
    public async Task CreateLibraryAsync_RejectsAFolderThatContainsAnotherLibrary()
    {
        await CreateAsync("Seinen", Path.Combine("Manga", "Seinen"));

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAsync("Manga", "Manga"));

        Assert.Equal("Esa carpeta contiene la biblioteca \"Seinen\".", error.Message);
    }

    [Fact]
    public async Task CreateLibraryAsync_RejectedFolderIsNotCreatedOnDisk()
    {
        await CreateAsync("Manga", "Manga");

        await Assert.ThrowsAsync<InvalidOperationException>(() => CreateAsync("Seinen", Path.Combine("Manga", "Seinen")));

        Assert.False(Directory.Exists(Path.Combine(_tempDir, "Manga", "Seinen")));
    }

    [Fact]
    public async Task CreateLibraryAsync_AllowsSiblingsThatShareAPrefix()
    {
        await CreateAsync("Manga", "Manga");

        var result = await CreateAsync("Manga Color", "MangaColor");

        Assert.NotNull(result);
    }

    [Fact]
    public async Task UpdateLibraryAsync_RejectsMovingOntoAnotherLibrary()
    {
        await CreateAsync("Manga", "Manga");
        var comics = await CreateAsync("Comics", "Comics");

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => _service.UpdateLibraryAsync(
            Owner, comics!.Id, new DiarSpeicherUpdateLibraryInput { Path = Path.Combine(_tempDir, "Manga") }));

        Assert.Equal("Esa carpeta ya es la biblioteca \"Manga\".", error.Message);
    }

    [Fact]
    public async Task UpdateLibraryAsync_KeepingItsOwnPathIsNotAConflict()
    {
        var manga = await CreateAsync("Manga", "Manga");

        var result = await _service.UpdateLibraryAsync(
            Owner, manga!.Id, new DiarSpeicherUpdateLibraryInput { Name = "Manga Seinen", Path = manga.Path });

        Assert.NotNull(result);
        Assert.Equal("Manga Seinen", result.Name);
    }
}
