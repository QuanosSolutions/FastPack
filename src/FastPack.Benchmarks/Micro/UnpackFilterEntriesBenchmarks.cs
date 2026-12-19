using BenchmarkDotNet.Attributes;
using FastPack.Benchmarks.EndToEnd;
using FastPack.Lib.ManifestManagement;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;
using FastPack.Lib.Unpackers;

namespace FastPack.Benchmarks.Micro;

/// <summary>
/// Filters the entries of a large manifest like an unpack with an exclude filter does, without extracting anything.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class UnpackFilterEntriesBenchmarks
{
	private sealed class FilteringUnpacker : Unpacker
	{
		public void ApplyFilter(List<ManifestEntry> entries, UnpackOptions options) => FilterEntries(entries, options);
		public override Task<Manifest> GetManifestFromStream(Stream inputStream) => throw new NotSupportedException();
		public override Task<int> Extract(string inputFile, UnpackOptions options) => throw new NotSupportedException();
	}

	private readonly FilteringUnpacker _unpacker = new();
	private List<ManifestEntry> _entries = null!;
	private UnpackOptions _options = null!;

	[Params(20_000, 100_000)]
	public int FileCount { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		_options = new UnpackOptions { FilterType = TextMatchProviderType.Glob };
		_options.ExcludeFilters.Add("**/*.pdb");
	}

	// The filter removes entries from the list, so every iteration needs a fresh manifest.
	[IterationSetup]
	public void IterationSetup()
	{
		_entries = new List<ManifestEntry>(FileCount + 1);
		ManifestEntry directories = new() { Type = EntryType.Directory };
		HashSet<string> directoryPaths = new();
		for (int i = 0; i < FileCount; i++)
		{
			string directory = $"module{i % 40:D2}/part{i % 25:D2}";
			if (directoryPaths.Add(directory[..directory.IndexOf('/')]))
				directories.FileSystemEntries.Add(new ManifestFileSystemEntry { RelativePath = directory[..directory.IndexOf('/')] });
			if (directoryPaths.Add(directory))
				directories.FileSystemEntries.Add(new ManifestFileSystemEntry { RelativePath = directory });

			ManifestEntry entry = new() { Type = EntryType.File, Hash = i.ToString(), OriginalSize = 1 };
			entry.FileSystemEntries.Add(new ManifestFileSystemEntry { RelativePath = $"{directory}/file{i:D6}.{(i % 2 == 0 ? "dll" : "pdb")}" });
			_entries.Add(entry);
		}
		_entries.Add(directories);
	}

	[Benchmark]
	public int FilterEntries()
	{
		_unpacker.ApplyFilter(_entries, _options);
		return _entries.Count;
	}
}