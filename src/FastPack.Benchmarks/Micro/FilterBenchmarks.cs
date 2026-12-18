using BenchmarkDotNet.Attributes;
using FastPack.Benchmarks.EndToEnd;
using FastPack.Lib;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;

namespace FastPack.Benchmarks.Micro;

/// <summary>
/// Applies one glob include filter per selected path, which is what the diff extraction does
/// (every added/removed/changed file path becomes an include filter of an unpack run).
/// </summary>
[Config(typeof(VeryLongRunningBenchmarkConfig))]
[MemoryDiagnoser]
public class FilterBenchmarks
{
	private List<string> _paths = null!;
	private HashSet<string> _directories = null!;
	private UnpackOptions _options = null!;

	[Params(5_000)]
	public int PathCount { get; set; }

	[Params(100, 1_000)]
	public int FilterCount { get; set; }

	[Params(TextMatchProviderType.Glob, TextMatchProviderType.Regex)]
	public TextMatchProviderType FilterType { get; set; }

	[GlobalSetup]
	public void GlobalSetup()
	{
		List<string> files = Enumerable.Range(0, PathCount).Select(i => $"module{i % 40:D2}/part{i % 5}/file{i:D5}.dat").ToList();
		// like in a manifest, the parent directories are elements as well
		_directories = files.SelectMany(f => new[] { f[..f.IndexOf('/')], f[..f.LastIndexOf('/')] }).ToHashSet();
		_paths = files.Concat(_directories).ToList();
		_options = new UnpackOptions { FilterType = FilterType };
		IEnumerable<string> selected = files.Where((_, i) => i % (PathCount / FilterCount) == 0).Take(FilterCount);
		_options.IncludeFilters.AddRange(FilterType == TextMatchProviderType.Regex ? selected.Select(p => "^" + System.Text.RegularExpressions.Regex.Escape(p) + "$") : selected);
	}

	[Benchmark]
	public int Apply()
	{
		return new Filter().Apply(_paths, _options, '/', p => p, p => _directories.Contains(p)).Count;
	}
}