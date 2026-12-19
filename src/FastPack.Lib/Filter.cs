using System;
using System.Collections.Generic;
using System.Linq;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;

namespace FastPack.Lib;

internal class Filter : IFilter
{
	private record ElementState<T>
	{
		public T Element { get; init; }
		public string RelativePath { get; init; }
		public bool IsDirectory { get; init; }
		public bool RemoveIfChildrenMissing { get; init; }
	}

	// Sorts paths ordinally, but with the path separator before every other character. That keeps all descendants of a
	// directory directly behind it, which the include and exclude processing relies on. With a plain or culture-aware
	// sort, siblings like "dir-x" or "dir.x" end up between "dir" and "dir/file".
	private sealed class PathComparer : IComparer<string>
	{
		private readonly char _pathSeparator;

		public PathComparer(char pathSeparator)
		{
			_pathSeparator = pathSeparator;
		}

		public int Compare(string x, string y)
		{
			if (ReferenceEquals(x, y))
				return 0;
			if (x == null)
				return -1;
			if (y == null)
				return 1;

			int commonPrefixLength = x.AsSpan().CommonPrefixLength(y);
			if (commonPrefixLength == x.Length || commonPrefixLength == y.Length)
				return x.Length.CompareTo(y.Length);

			char xChar = x[commonPrefixLength];
			char yChar = y[commonPrefixLength];
			if (xChar == _pathSeparator)
				return -1;
			if (yChar == _pathSeparator)
				return 1;
			return xChar.CompareTo(yChar);
		}
	}

	private sealed class PatternMatcher
	{
		private readonly ITextMatchProvider _textMatchProvider;
		private readonly IExactPathTextMatchProvider _exactPathTextMatchProvider;
		private readonly bool _caseSensitive;
		private readonly HashSet<string> _exactPaths;
		private readonly List<string> _patterns = new();

		public PatternMatcher(IEnumerable<string> patterns, ITextMatchProvider textMatchProvider, bool caseSensitive)
		{
			_textMatchProvider = textMatchProvider;
			_caseSensitive = caseSensitive;
			_exactPathTextMatchProvider = textMatchProvider as IExactPathTextMatchProvider;
			_exactPaths = _exactPathTextMatchProvider != null ? new HashSet<string>(_exactPathTextMatchProvider.GetExactPathComparer(caseSensitive)) : null;

			foreach (string pattern in patterns)
			{
				if (_exactPathTextMatchProvider != null && _exactPathTextMatchProvider.TryGetExactPathKey(pattern, out string key))
					_exactPaths.Add(key);
				else
					_patterns.Add(pattern);
			}
		}

		public bool IsEmpty => _patterns.Count == 0 && (_exactPaths == null || _exactPaths.Count == 0);

		public bool IsMatch(string relativePath)
		{
			if (_exactPaths is { Count: > 0 } && _exactPaths.Contains(_exactPathTextMatchProvider.GetExactPathKey(relativePath)))
				return true;

			foreach (string pattern in _patterns)
			{
				if (_textMatchProvider.IsMatch(relativePath, pattern, _caseSensitive))
					return true;
			}

			return false;
		}
	}

	internal ITextMatchProviderFactory TextMatchProviderFactory { get; set; } = new TextMatchProviderFactory();

	public virtual List<T> Apply<T>(IEnumerable<T> elements, IFilterOptions options, char pathSeparator, Func<T, string> getRelativePathFunc, Func<T, bool> isDirectoryFunc)
	{
		if (!options.IncludeFilters.Any() && !options.ExcludeFilters.Any())
			return elements.ToList();

		ITextMatchProvider textMatchProvider = TextMatchProviderFactory.GetProvider(options.FilterType);
		PatternMatcher includeFilters = new(textMatchProvider.NormalizePathFilters(options.IncludeFilters, pathSeparator), textMatchProvider, !options.FilterCaseInsensitive);
		PatternMatcher excludeFilters = new(textMatchProvider.NormalizePathFilters(options.ExcludeFilters, pathSeparator), textMatchProvider, !options.FilterCaseInsensitive);

		// The relative path of an element is needed in every step, and getting it can be expensive (e.g. Path.GetRelativePath
		// when packing), so it is determined only once per element.
		PathComparer pathComparer = new(pathSeparator);
		List<ElementState<T>> elementsSortedByRelativePath = elements
			.Select(e => new ElementState<T> { Element = e, RelativePath = getRelativePathFunc(e), IsDirectory = isDirectoryFunc(e) })
			.OrderBy(e => e.RelativePath, pathComparer)
			.ToList();

		List<ElementState<T>> includedElements = ProcessIncludes(elementsSortedByRelativePath, pathSeparator, pathComparer, includeFilters);
		List<ElementState<T>> remainingElements = ProcessExcludes(includedElements, pathSeparator, excludeFilters);
		remainingElements = RemoveOrphanedDirectories(remainingElements, pathSeparator);

		return remainingElements.ConvertAll(e => e.Element);
	}

	private static List<ElementState<T>> ProcessIncludes<T>(List<ElementState<T>> elementsSortedByRelativePath, char pathSeparator, PathComparer pathComparer, PatternMatcher includeFilters)
	{
		if (includeFilters.IsEmpty)
			return elementsSortedByRelativePath;

		Dictionary<string, ElementState<T>> pathToElementMap = new();
		Dictionary<string, ElementState<T>> filteredElementStates = new();

		for (int i = 0; i <= elementsSortedByRelativePath.Count - 1; i++)
		{
			ElementState<T> state = elementsSortedByRelativePath[i];
			string relativePath = state.RelativePath;
			pathToElementMap[relativePath] = state;

			bool included = includeFilters.IsMatch(relativePath);

			if (!included)
				continue;

			filteredElementStates[relativePath] = state;

			if (state.IsDirectory)
			{
				// find all children and add them
				for (int c = i + 1; c <= elementsSortedByRelativePath.Count - 1; c++)
				{
					ElementState<T> childState = elementsSortedByRelativePath[c];

					// the children directly follow the directory in the sorted list
					if (!IsDescendant(childState.RelativePath, relativePath, pathSeparator))
						break;

					i = c;
					filteredElementStates[childState.RelativePath] = childState;
				}
			}
			else
			{
				// check if include filter applies to any parent folder, if so add the parent directory to the filtered elements
				for (int separatorIndex = relativePath.IndexOf(pathSeparator); separatorIndex >= 0; separatorIndex = relativePath.IndexOf(pathSeparator, separatorIndex + 1))
				{
					string segmentPath = relativePath[..separatorIndex];

					if (!filteredElementStates.ContainsKey(segmentPath))
						filteredElementStates[segmentPath] = pathToElementMap[segmentPath] with { RemoveIfChildrenMissing = true };
				}
			}
		}

		return filteredElementStates.OrderBy(e => e.Key, pathComparer).Select(kv => kv.Value).ToList();
	}

	// Both of the following steps copy the remaining elements into a new list instead of removing elements from the
	// given one. Removing an element shifts all elements behind it, which makes removing many elements quadratic.

	private static List<ElementState<T>> ProcessExcludes<T>(List<ElementState<T>> includedElementsSortedByRelativePath, char pathSeparator, PatternMatcher excludeFilters)
	{
		if (excludeFilters.IsEmpty)
			return includedElementsSortedByRelativePath;

		List<ElementState<T>> remainingElements = new(includedElementsSortedByRelativePath.Count);
		for (int i = 0; i < includedElementsSortedByRelativePath.Count; i++)
		{
			ElementState<T> state = includedElementsSortedByRelativePath[i];

			if (!excludeFilters.IsMatch(state.RelativePath))
			{
				remainingElements.Add(state);
				continue;
			}

			if (!state.IsDirectory)
				continue;

			// skip all children of the excluded directory, which directly follow it in the sorted list
			while (i + 1 < includedElementsSortedByRelativePath.Count && IsDescendant(includedElementsSortedByRelativePath[i + 1].RelativePath, state.RelativePath, pathSeparator))
				i++;
		}

		return remainingElements;
	}

	private static List<ElementState<T>> RemoveOrphanedDirectories<T>(List<ElementState<T>> includedElementsSortedByRelativePath, char pathSeparator)
	{
		// Handle directories that were included only because of their children. If no children are left, they have to be removed.
		// The elements are processed from the end, so that a directory is checked against the element that remains
		// behind it after the removal of its orphaned subdirectories.
		List<ElementState<T>> remainingElementsInReverseOrder = new(includedElementsSortedByRelativePath.Count);
		for (int i = includedElementsSortedByRelativePath.Count - 1; i >= 0; i--)
		{
			ElementState<T> state = includedElementsSortedByRelativePath[i];
			if (state.RemoveIfChildrenMissing)
			{
				// the directory stays if the next remaining entry is one of its descendants
				bool hasChildren = remainingElementsInReverseOrder.Count > 0 && IsDescendant(remainingElementsInReverseOrder[^1].RelativePath, state.RelativePath, pathSeparator);
				if (!hasChildren)
					continue;
			}

			remainingElementsInReverseOrder.Add(state);
		}

		remainingElementsInReverseOrder.Reverse();
		return remainingElementsInReverseOrder;
	}

	/// <summary>
	/// Returns whether <paramref name="path"/> starts with <paramref name="directoryPath"/> followed by the separator,
	/// without building the directory path with the separator.
	/// </summary>
	private static bool IsDescendant(string path, string directoryPath, char pathSeparator)
	{
		return path.Length > directoryPath.Length &&
		       path[directoryPath.Length] == pathSeparator &&
		       path.StartsWith(directoryPath, StringComparison.Ordinal);
	}
}