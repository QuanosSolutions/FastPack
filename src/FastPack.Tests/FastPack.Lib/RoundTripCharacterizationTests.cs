using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using FastPack.Lib;
using FastPack.Lib.Actions;
using FastPack.Lib.Diff;
using FastPack.Lib.Logging;
using FastPack.Lib.ManifestManagement;
using FastPack.Lib.ManifestManagement.Serialization;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;
using FastPack.Lib.Unpackers;
using FastPack.TestFramework.Common;
using Moq;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

/// <summary>
/// End-to-end tests that pin the observable behavior of pack, unpack and diff
/// (file contents, metadata, filtering, archive layout) so that internal
/// performance changes can be verified not to change any results.
/// </summary>
[TestFixture]
public class RoundTripCharacterizationTests
{
	private static readonly DateTime FixedWriteTimeUtc = new(2021, 3, 4, 5, 6, 7, DateTimeKind.Utc);

	private static ILogger CreateLogger() => new TextWriterLogger(TextWriter.Null) { Quiet = true };

	private static Dictionary<string, byte[]> CreateSourceTree(string root)
	{
		Random random = new(1234);
		Dictionary<string, byte[]> files = new();

		byte[] CreateContent(int size, bool compressible)
		{
			byte[] data = new byte[size];
			if (compressible)
			{
				for (int i = 0; i < size; i++)
					data[i] = (byte)('a' + random.Next(0, 6));
			}
			else
				random.NextBytes(data);
			return data;
		}

		byte[] duplicate = CreateContent(5000, true);

		for (int i = 0; i < 60; i++)
		{
			string relativePath = Path.Combine($"dir{i % 5}", $"sub{i % 3}", $"file{i}.bin");
			files[relativePath] = i % 4 == 0 ? duplicate : CreateContent(random.Next(1, 20000), i % 2 == 0);
		}

		files["empty.txt"] = Array.Empty<byte>();
		files[Path.Combine("dir0", "empty-duplicate-1.txt")] = Array.Empty<byte>();
		// larger than the 2 MiB decompression chunk size and the 4 KiB stream buffers
		files[Path.Combine("big", "large-compressible.bin")] = CreateContent(5 * 1024 * 1024 + 123, true);
		files[Path.Combine("big", "large-random.bin")] = CreateContent(3 * 1024 * 1024 + 7, false);
		files[Path.Combine("big", "large-random-copy.bin")] = files[Path.Combine("big", "large-random.bin")];

		foreach ((string relativePath, byte[] content) in files)
		{
			string fullPath = Path.Combine(root, relativePath);
			Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
			File.WriteAllBytes(fullPath, content);
			File.SetLastWriteTimeUtc(fullPath, FixedWriteTimeUtc);
		}

		Directory.CreateDirectory(Path.Combine(root, "emptyDir", "nestedEmptyDir"));
		return files;
	}

	private static void AssertTreeEquals(string root, Dictionary<string, byte[]> expectedFiles, bool checkLastWriteTime)
	{
		string[] actualFiles = Directory.GetFiles(root, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(root, f)).OrderBy(f => f, StringComparer.Ordinal).ToArray();
		actualFiles.Should().BeEquivalentTo(expectedFiles.Keys.OrderBy(f => f, StringComparer.Ordinal));

		foreach ((string relativePath, byte[] content) in expectedFiles)
		{
			string fullPath = Path.Combine(root, relativePath);
			File.ReadAllBytes(fullPath).Should().Equal(content, $"content of '{relativePath}' must be restored");
			if (checkLastWriteTime)
				File.GetLastWriteTimeUtc(fullPath).Should().Be(FixedWriteTimeUtc, $"last write time of '{relativePath}' must be restored");
		}

		Directory.Exists(Path.Combine(root, "emptyDir", "nestedEmptyDir")).Should().BeTrue();
	}

	private static async Task<string> Pack(string sourceDirectory, string targetDirectory, CompressionAlgorithm compressionAlgorithm, long? maxMemory = null, int? parallelism = null)
	{
		string archivePath = Path.Combine(targetDirectory, $"archive-{Guid.NewGuid():N}.fup");
		int result = await new PackAction(CreateLogger(), new PackOptions {
			InputDirectoryPath = sourceDirectory,
			OutputFilePath = archivePath,
			CompressionAlgorithm = compressionAlgorithm,
			MaxMemory = maxMemory,
			MaxDegreeOfParallelism = parallelism,
			QuietMode = true
		}).Run();
		result.Should().Be(0);
		return archivePath;
	}

	private static async Task Unpack(string archivePath, string outputDirectory, OptimizeForCopyOnWriteFilesystem cow = OptimizeForCopyOnWriteFilesystem.Off, int? parallelism = null, Action<UnpackOptions> configure = null)
	{
		UnpackOptions options = new() {
			InputFilePath = archivePath,
			OutputDirectoryPath = outputDirectory,
			OptimizeForCopyOnWriteFilesystem = cow,
			MaxDegreeOfParallelism = parallelism,
			QuietMode = true
		};
		configure?.Invoke(options);
		int result = await new UnpackAction(CreateLogger(), options).Run();
		result.Should().Be(0);
	}

	private static async Task<Manifest> ReadManifest(string archivePath)
	{
		await using FileStream stream = File.OpenRead(archivePath);
		IUnpacker unpacker = await new ArchiveUnpackerFactory().GetUnpacker(stream, CreateLogger());
		return await unpacker.GetManifestFromStream(stream);
	}

	[TestCase(CompressionAlgorithm.Deflate, OptimizeForCopyOnWriteFilesystem.Off, null)]
	[TestCase(CompressionAlgorithm.Deflate, OptimizeForCopyOnWriteFilesystem.On, null)]
	[TestCase(CompressionAlgorithm.NoCompression, OptimizeForCopyOnWriteFilesystem.Off, null)]
	[TestCase(CompressionAlgorithm.NoCompression, OptimizeForCopyOnWriteFilesystem.On, null)]
	[TestCase(CompressionAlgorithm.Deflate, OptimizeForCopyOnWriteFilesystem.Off, 1)]
	public async Task Pack_And_Unpack_Restores_Identical_Tree(CompressionAlgorithm compressionAlgorithm, OptimizeForCopyOnWriteFilesystem cow, int? parallelism)
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		string target = Path.Combine(testContext.TestRootDirectoryPath, "target");
		Dictionary<string, byte[]> files = CreateSourceTree(source);

		string archive = await Pack(source, testContext.TestRootDirectoryPath, compressionAlgorithm, parallelism: parallelism);
		await Unpack(archive, target, cow, parallelism);

		AssertTreeEquals(target, files, true);
	}

	[Test]
	public async Task Pack_With_Small_MaxMemory_Uses_Sequential_Path_And_Restores_Identical_Tree()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		string target = Path.Combine(testContext.TestRootDirectoryPath, "target");
		Dictionary<string, byte[]> files = CreateSourceTree(source);

		// 64 KiB: the big files are written sequentially, the small ones are throttled by the memory limit
		string archive = await Pack(source, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate, maxMemory: 64 * 1024);
		await Unpack(archive, target, OptimizeForCopyOnWriteFilesystem.On);

		AssertTreeEquals(target, files, true);
	}

	[Test]
	public async Task Unpack_With_Copy_On_Write_Restores_A_Mode_Without_Read_Permission_On_Duplicates()
	{
		// The return is unreachable after Assert.Ignore, but lets the platform analyzer (CA1416) see the guard.
		if (OperatingSystem.IsWindows())
		{
			Assert.Ignore("Unix file modes are not restored on Windows.");
			return;
		}

		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		string target = Path.Combine(testContext.TestRootDirectoryPath, "target");
		Directory.CreateDirectory(source);
		File.WriteAllText(Path.Combine(source, "first.txt"), "duplicate");
		File.WriteAllText(Path.Combine(source, "second.txt"), "duplicate");

		string archive = await Pack(source, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);

		// The source files must stay readable to be packed, so the write-only mode is set in the manifest afterwards.
		const UnixFileMode writeOnly = UnixFileMode.UserWrite;
		await using (FileStream stream = new(archive, FileMode.Open, FileAccess.ReadWrite))
		{
			IUnpacker unpacker = await new ArchiveUnpackerFactory().GetUnpacker(stream, CreateLogger());
			Manifest manifest = await unpacker.GetManifestFromStream(stream);
			ManifestEntry fileEntry = manifest.Entries.Single(e => e.Type == EntryType.File);
			fileEntry.FileSystemEntries.Should().HaveCount(2);
			fileEntry.FileSystemEntries.ForEach(e => e.FilePermissions = writeOnly);

			stream.Seek(Constants.FastpackFileDataIndex, SeekOrigin.Begin);
			using BinaryReader reader = new(stream, System.Text.Encoding.UTF8, true);
			long manifestIndex = reader.ReadInt64();
			stream.SetLength(manifestIndex);
			stream.Seek(manifestIndex, SeekOrigin.Begin);
			await new BinaryArchiveManifestWriterV1().WriteManifest(stream, manifest);
		}

		await Unpack(archive, target, OptimizeForCopyOnWriteFilesystem.On);

		File.GetUnixFileMode(Path.Combine(target, "first.txt")).Should().Be(writeOnly);
		File.GetUnixFileMode(Path.Combine(target, "second.txt")).Should().Be(writeOnly);
	}

	[TestCase(OptimizeForCopyOnWriteFilesystem.Off)]
	[TestCase(OptimizeForCopyOnWriteFilesystem.On)]
	public async Task Unpack_Restores_All_Timestamps_Of_Duplicates(OptimizeForCopyOnWriteFilesystem cow)
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		string target = Path.Combine(testContext.TestRootDirectoryPath, "target");
		Directory.CreateDirectory(source);
		string[] fileNames = { "first.txt", "second.txt", "third.txt" };
		for (int i = 0; i < fileNames.Length; i++)
		{
			string path = Path.Combine(source, fileNames[i]);
			File.WriteAllText(path, "duplicate");
			File.SetCreationTimeUtc(path, new DateTime(2020, 1, 1 + i, 1, 2, 3, DateTimeKind.Utc));
			File.SetLastWriteTimeUtc(path, new DateTime(2020, 2, 1 + i, 1, 2, 3, DateTimeKind.Utc));
			File.SetLastAccessTimeUtc(path, new DateTime(2020, 3, 1 + i, 1, 2, 3, DateTimeKind.Utc));
		}

		string archive = await Pack(source, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);
		ManifestEntry fileEntry = (await ReadManifest(archive)).Entries.Single(e => e.Type == EntryType.File);
		fileEntry.FileSystemEntries.Should().HaveCount(fileNames.Length);

		await Unpack(archive, target, cow);

		foreach (ManifestFileSystemEntry entry in fileEntry.FileSystemEntries)
		{
			string path = Path.Combine(target, entry.RelativePath);
			File.GetLastWriteTimeUtc(path).Should().Be(entry.LastWriteDateUtc!.Value, $"last write time of '{entry.RelativePath}' must be restored");
			File.GetLastAccessTimeUtc(path).Should().Be(entry.LastAccessDateUtc!.Value, $"last access time of '{entry.RelativePath}' must be restored");
			// Linux does not allow setting the creation (birth) time.
			if (OperatingSystem.IsWindows())
				File.GetCreationTimeUtc(path).Should().Be(entry.CreationDateUtc!.Value, $"creation time of '{entry.RelativePath}' must be restored");
		}
	}

	[Test]
	public async Task Pack_Produces_Consistent_Manifest()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		Dictionary<string, byte[]> files = CreateSourceTree(source);

		string archive = await Pack(source, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);
		Manifest manifest = await ReadManifest(archive);

		List<ManifestEntry> fileEntries = manifest.Entries.Where(e => e.Type == EntryType.File).ToList();
		fileEntries.SelectMany(e => e.FileSystemEntries).Should().HaveCount(files.Count);
		fileEntries.Should().HaveCount(files.Values.Select(Convert.ToBase64String).Distinct().Count(), "duplicates must be stored only once");
		fileEntries.Select(e => e.Hash).Should().OnlyHaveUniqueItems();

		// data blocks must not overlap and must lie between header and manifest
		long position = Constants.FastpackFileDataIndex + sizeof(long);
		foreach (ManifestEntry entry in fileEntries.OrderBy(e => e.DataIndex).ThenBy(e => e.DataSize))
		{
			entry.DataIndex.Should().Be(position);
			position += entry.DataSize;
		}

		manifest.Entries.Should().BeInDescendingOrder(e => e.DataIndex);
		manifest.Entries.Single(e => e.Type == EntryType.Directory).FileSystemEntries.Select(e => e.RelativePath)
			.Should().Contain(new[] { "emptyDir", "emptyDir/nestedEmptyDir", "dir0/sub0", "big" });
	}

	[TestCase(TextMatchProviderType.Glob, "dir1/**", "dir1")]
	[TestCase(TextMatchProviderType.Regex, @"^dir2/.*\.bin$", "dir2")]
	[TestCase(TextMatchProviderType.StartsWith, "dir3/", "dir3")]
	public async Task Unpack_With_Include_Filter_Extracts_Only_Matching_Files(TextMatchProviderType filterType, string filter, string expectedTopDirectory)
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		string target = Path.Combine(testContext.TestRootDirectoryPath, "target");
		Dictionary<string, byte[]> files = CreateSourceTree(source);

		string archive = await Pack(source, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);
		await Unpack(archive, target, configure: o => {
			o.FilterType = filterType;
			o.IncludeFilters.Add(filter);
		});

		Dictionary<string, byte[]> expected = files.Where(f => f.Key.StartsWith(expectedTopDirectory + Path.DirectorySeparatorChar)).ToDictionary(f => f.Key, f => f.Value);
		expected.Should().NotBeEmpty();
		string[] actual = Directory.GetFiles(target, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target, f)).ToArray();
		actual.Should().BeEquivalentTo(expected.Keys);
		foreach ((string relativePath, byte[] content) in expected)
			File.ReadAllBytes(Path.Combine(target, relativePath)).Should().Equal(content);
	}

	[Test]
	public async Task Unpack_With_Many_Glob_Include_Filters_Extracts_Exactly_Those_Files()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string source = Path.Combine(testContext.TestRootDirectoryPath, "source");
		string target = Path.Combine(testContext.TestRootDirectoryPath, "target");
		Dictionary<string, byte[]> files = CreateSourceTree(source);
		List<string> selected = files.Keys.Where((_, i) => i % 3 == 0).ToList();

		string archive = await Pack(source, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);
		await Unpack(archive, target, configure: o => {
			o.FilterType = TextMatchProviderType.Glob;
			o.IncludeFilters.AddRange(selected.Select(p => p.Replace(Path.DirectorySeparatorChar, '/')));
		});

		string[] actual = Directory.GetFiles(target, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(target, f)).ToArray();
		actual.Should().BeEquivalentTo(selected);
	}

	[Test]
	public async Task Diff_With_Extraction_Extracts_Added_Removed_And_Changed_Files()
	{
		using FastPackTestContext testContext = FastPackTestContext.Create(true);
		string first = Path.Combine(testContext.TestRootDirectoryPath, "first");
		string second = Path.Combine(testContext.TestRootDirectoryPath, "second");
		Dictionary<string, byte[]> files = CreateSourceTree(first);
		CreateSourceTree(second);

		List<string> fileKeys = files.Keys.Where(k => k.StartsWith("dir")).OrderBy(k => k, StringComparer.Ordinal).ToList();
		List<string> removed = fileKeys.Take(5).ToList();
		List<string> changed = fileKeys.Skip(5).Take(5).ToList();
		List<string> added = Enumerable.Range(0, 5).Select(i => Path.Combine("added", $"new{i}.txt")).ToList();

		foreach (string path in removed)
			File.Delete(Path.Combine(second, path));
		foreach (string path in changed)
			File.WriteAllBytes(Path.Combine(second, path), new byte[files[path].Length + 10]);
		Directory.CreateDirectory(Path.Combine(second, "added"));
		foreach (string path in added)
			File.WriteAllText(Path.Combine(second, path), path);

		string firstArchive = await Pack(first, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);
		string secondArchive = await Pack(second, testContext.TestRootDirectoryPath, CompressionAlgorithm.Deflate);
		string extraction = Path.Combine(testContext.TestRootDirectoryPath, "extraction");

		Mock<IDiffReporter> reporterMock = new();
		DiffReport report = null;
		reporterMock.Setup(r => r.PrintReport(It.IsAny<DiffReport>(), It.IsAny<bool>())).Callback<DiffReport, bool>((r, _) => report = r).Returns(Task.CompletedTask);
		Mock<IDiffReporterFactory> reporterFactoryMock = new();
		reporterFactoryMock.Setup(f => f.GetDiffReporter(It.IsAny<OutputFormat>(), It.IsAny<ILogger>())).Returns(reporterMock.Object);

		DiffAction diffAction = new(CreateLogger(), new DiffOptions {
			FirstFilePath = firstArchive,
			SecondFilePath = secondArchive,
			ExtractionEnabled = true,
			ExtractionDirectoryPath = extraction,
			DiffSettings = DiffOptions.DiffSetting.Size
		}) {
			ProcessAbstraction = new Mock<IProcessAbstraction>().Object,
			DiffReporterFactory = reporterFactoryMock.Object
		};

		(await diffAction.Run()).Should().Be(0);

		static string ToManifestPath(string p) => p.Replace(Path.DirectorySeparatorChar, '/');
		// the new directory itself is reported as added entry as well
		report.AddedEntries.Select(e => e.RelativePath).Should().BeEquivalentTo(added.Select(ToManifestPath).Append("added"));
		report.RemovedEntries.Select(e => e.RelativePath).Should().BeEquivalentTo(removed.Select(ToManifestPath));
		report.ChangedSizeEntries.Select(e => e.First.RelativePath).Should().BeEquivalentTo(changed.Select(ToManifestPath));

		string[] Files(string directory) => Directory.GetFiles(directory, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(directory, f)).ToArray();
		Files(Path.Combine(extraction, "Added")).Should().BeEquivalentTo(added);
		Files(Path.Combine(extraction, "Removed")).Should().BeEquivalentTo(removed);
		Files(Path.Combine(extraction, "Changed", "1")).Should().BeEquivalentTo(changed);
		Files(Path.Combine(extraction, "Changed", "2")).Should().BeEquivalentTo(changed);
		foreach (string path in changed)
		{
			File.ReadAllBytes(Path.Combine(extraction, "Changed", "1", path)).Should().Equal(files[path]);
			File.ReadAllBytes(Path.Combine(extraction, "Changed", "2", path)).Should().Equal(new byte[files[path].Length + 10]);
		}
	}
}