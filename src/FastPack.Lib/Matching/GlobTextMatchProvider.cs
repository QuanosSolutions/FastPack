using System;
using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.Generic;
using DotNet.Globbing;

namespace FastPack.Lib.Matching;

class GlobTextMatchProvider : ITextMatchProvider, IExactPathTextMatchProvider
{
	private static readonly SearchValues<char> GlobSpecialCharacters = SearchValues.Create("*?[]{}!");

	// Parsing a glob is much more expensive than matching it. Filters match every path against every pattern,
	// so each pattern is parsed only once per provider instance.
	private readonly ConcurrentDictionary<(string Pattern, bool CaseSensitive), Glob> _parsedGlobs = new();

	public bool IsMatch(string text, string pattern, bool caseSensitive)
	{
		Glob glob = _parsedGlobs.GetOrAdd((pattern, caseSensitive), static key =>
			Glob.Parse(key.Pattern, new GlobOptions { Evaluation = new EvaluationOptions { CaseInsensitive = !key.CaseSensitive } }));
		return glob.IsMatch(text);
	}

	public bool IsPatternValid(string pattern)
	{
		try
		{
			Glob.Parse(pattern);
			return true;
		}
		catch
		{
			return false;
		}
	}

	public IEnumerable<string> NormalizePathFilters(IEnumerable<string> paths, char desiredPathSeparator)
	{
		// we dont have to do anything here. The glob implementation is smart enough to support slashes and backslashes
		return paths;
	}

	public bool TryGetExactPathKey(string pattern, out string key)
	{
		key = null;
		if (pattern.Length == 0 || pattern.AsSpan().ContainsAny(GlobSpecialCharacters))
			return false;

		// The glob treats slashes and backslashes as the same separator. Leading, trailing or repeated separators
		// are left to the glob implementation.
		string normalizedPattern = GetExactPathKey(pattern);
		if (normalizedPattern.StartsWith('/') || normalizedPattern.EndsWith('/') || normalizedPattern.Contains("//", StringComparison.Ordinal))
			return false;

		key = normalizedPattern;
		return true;
	}

	public string GetExactPathKey(string path)
	{
		return path.Replace('\\', '/');
	}

	public IEqualityComparer<string> GetExactPathComparer(bool caseSensitive)
	{
		return caseSensitive ? StringComparer.Ordinal : StringComparer.OrdinalIgnoreCase;
	}
}