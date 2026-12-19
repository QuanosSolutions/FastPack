using BenchmarkDotNet.Attributes;
using FastPack.Benchmarks.EndToEnd;
using FastPack.Lib;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;

namespace FastPack.Benchmarks.Micro;

/// <summary>
/// Applies filters that remove many elements from a large tree. That stresses the exclude processing and the removal
/// of directories that were only included because of their children, rather than the matching of the patterns.
/// </summary>
[Config(typeof(LongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class FilterExcludeBenchmarks
{
	public enum FilterCase
	{
		/// <summary>Excludes every second file with one glob.</summary>
		ExcludeHalfOfTheFiles,
		/// <summary>Includes the files of one type and excludes them again in a fifth of the directories, which leaves those directories orphaned.</summary>
		IncludeAndExcludeWithOrphanedDirectories
	}

	private List<string> _paths = null!;
	private HashSet<string> _directories = null!;
	private string _rootDirectory = null!;
	private List<string> _fullPaths = null!;
	private HashSet<string> _fullDirectoryPaths = null!;
	private PackOptions _options = null!;

	[Params(20_000, 100_000)]
	public int FileCount { get; set; }

	[Params(FilterCase.ExcludeHalfOfTheFiles, FilterCase.IncludeAndExcludeWithOrphanedDirectories)]
	public FilterCase Case { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		List<string> files = Enumerable.Range(0, FileCount).Select(i => $"module{i % 40:D2}/part{i % 25:D2}/file{i:D6}.{(i % 2 == 0 ? "dll" : "pdb")}").ToList();
		// like on disk, the parent directories are elements as well
		_directories = files.SelectMany(f => new[] { f[..f.IndexOf('/')], f[..f.LastIndexOf('/')] }).ToHashSet();
		_paths = files.Concat(_directories).ToList();
		// When packing, the filter gets full paths and determines the relative paths with Path.GetRelativePath.
		_rootDirectory = Path.Combine(Path.GetTempPath(), "FastPack.Benchmarks", "filter-root");
		_fullPaths = _paths.Select(p => Path.Combine(_rootDirectory, p.Replace('/', Path.DirectorySeparatorChar))).ToList();
		_fullDirectoryPaths = _directories.Select(p => Path.Combine(_rootDirectory, p.Replace('/', Path.DirectorySeparatorChar))).ToHashSet();

		_options = new PackOptions { FilterType = TextMatchProviderType.Glob };
		switch (Case)
		{
			case FilterCase.ExcludeHalfOfTheFiles:
				_options.ExcludeFilters.Add("**/*.pdb");
				break;
			case FilterCase.IncludeAndExcludeWithOrphanedDirectories:
				_options.IncludeFilters.Add("**/*.dll");
				_options.ExcludeFilters.Add("**/part0*/*.dll");
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(Case), Case, null);
		}
	}

	[Benchmark]
	public int Apply()
	{
		return new Filter().Apply(_paths, _options, '/', p => p, p => _directories.Contains(p)).Count;
	}

	[Benchmark]
	public int ApplyWithRelativePathsOfFullPaths()
	{
		return new Filter().Apply(_fullPaths, _options, Path.DirectorySeparatorChar, p => Path.GetRelativePath(_rootDirectory, p), p => _fullDirectoryPaths.Contains(p)).Count;
	}
}