using System.Collections.Generic;

namespace FastPack.Lib.Matching;

// Implemented by text match providers for which some patterns only match paths that are equal to the pattern.
// Filters look those patterns up in a set instead of matching every path against every pattern.
internal interface IExactPathTextMatchProvider
{
	bool TryGetExactPathKey(string pattern, out string key);
	string GetExactPathKey(string path);
	IEqualityComparer<string> GetExactPathComparer(bool caseSensitive);
}