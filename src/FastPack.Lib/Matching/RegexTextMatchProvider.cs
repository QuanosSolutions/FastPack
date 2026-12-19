using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace FastPack.Lib.Matching;

class RegexTextMatchProvider : ITextMatchProvider
{
	private const RegexOptions DefaultOptions = RegexOptions.Singleline | RegexOptions.CultureInvariant;

	// The static Regex cache only holds 15 patterns by default, which is far too small when filtering
	// with many patterns (e.g. one pattern per file). Therefore each pattern is constructed only once per provider instance.
	private readonly ConcurrentDictionary<(string Pattern, bool CaseSensitive), Regex> _regexes = new();

	public bool IsMatch(string text, string pattern, bool caseSensitive)
	{
		Regex regex = _regexes.GetOrAdd((pattern, caseSensitive), static key =>
			new Regex(key.Pattern, key.CaseSensitive ? DefaultOptions : DefaultOptions | RegexOptions.IgnoreCase));
		return regex.IsMatch(text);
	}

	public bool IsPatternValid(string pattern)
	{
		try
		{
			// ReSharper disable once ObjectCreationAsStatement
			new Regex(pattern);
			return true;
		}
		catch
		{
			return false;
		}
	}

	public IEnumerable<string> NormalizePathFilters(IEnumerable<string> paths, char desiredPathSeparator)
	{
		string regexEscapedBackSlash = Regex.Escape(@"\");
		foreach (string path in paths)
		{
			yield return desiredPathSeparator switch {
				// replace forward slashes with regex escaped backslashes if the desired path separator is a backslash
				'\\' => path.Replace("/", regexEscapedBackSlash),
				// replace regex escaped backslashes with forward slashes if the desired path separator is a forward slash
				'/' => path.Replace(regexEscapedBackSlash, "/"),
				_ => path
			};
		}
	}
}