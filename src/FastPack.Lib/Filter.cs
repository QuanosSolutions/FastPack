using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;

namespace FastPack.Lib;

internal class Filter : IFilter
{
	private class ElementState<T>
	{
		public T Element { get; init; }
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
		
		List<ElementState<T>> includedElementsSortedByRelativePath = ProcessIncludes(elements, pathSeparator, getRelativePathFunc, isDirectoryFunc, includeFilters);
		List<ElementState<T>> remainingElements = ProcessExcludes(pathSeparator, getRelativePathFunc, isDirectoryFunc, excludeFilters, includedElementsSortedByRelativePath);
		remainingElements = RemoveOrphanedDirectories(pathSeparator, getRelativePathFunc, remainingElements);

		return remainingElements.ConvertAll(e => e.Element);
	}

	private static List<ElementState<T>> ProcessIncludes<T>(IEnumerable<T> elements, char pathSeparator, Func<T, string> getRelativePathFunc, Func<T, bool> isDirectoryFunc, PatternMatcher includeFilters)
	{
		PathComparer pathComparer = new(pathSeparator);
		List<T> elementsSortedByRelativePath = elements.OrderBy(getRelativePathFunc, pathComparer).ToList();

		if (includeFilters.IsEmpty)
			return elementsSortedByRelativePath.ConvertAll(e => new ElementState<T> {Element = e});

		Dictionary<string, T> pathToElementMap = new();
		Dictionary<string, ElementState<T>> filteredElementStates = new();

		for (int i = 0; i <= elementsSortedByRelativePath.Count - 1; i++)
		{
			T element = elementsSortedByRelativePath[i];
			string relativePath = getRelativePathFunc(element);
			pathToElementMap[relativePath] = element;

			bool included = includeFilters.IsMatch(relativePath);

			if (!included)
				continue;

			filteredElementStates[relativePath] = new ElementState<T> {Element = element};

			if (isDirectoryFunc(element))
			{
				string directoryWithSeparator = relativePath + pathSeparator;

				// find all children and add them
				for (int c = i + 1; c <= elementsSortedByRelativePath.Count - 1; c++)
				{
					T childElement = elementsSortedByRelativePath[c];

					// we check if the child entry starts with the directory including the separator, if so we include the directory
					string childRelativePath = getRelativePathFunc(childElement);
					if (!childRelativePath.StartsWith(directoryWithSeparator, StringComparison.Ordinal))
						break;

					i = c;
					filteredElementStates[childRelativePath] = new ElementState<T> {Element = childElement};
				}
			}
			else
			{
				// check if include filter applies to any parent folder, if so add the parent directory to the filtered elements

				StringBuilder includePathBuilder = new();
				foreach (string segment in relativePath.Split(pathSeparator)[..^1])
				{
					if (includePathBuilder.Length > 0)
						includePathBuilder.Append(pathSeparator);

					includePathBuilder.Append(segment);

					string segmentPath = includePathBuilder.ToString();

					if (!filteredElementStates.ContainsKey(segmentPath))
						filteredElementStates[segmentPath] = new ElementState<T> {Element = pathToElementMap[segmentPath], RemoveIfChildrenMissing = true};
				}
			}
		}

		return filteredElementStates.OrderBy(e => e.Key, pathComparer).Select(kv => kv.Value).ToList();
	}

	// Both of the following steps copy the remaining elements into a new list instead of removing elements from the
	// given one. Removing an element shifts all elements behind it, which makes removing many elements quadratic.

	private static List<ElementState<T>> ProcessExcludes<T>(char pathSeparator, Func<T, string> getRelativePathFunc,
		Func<T, bool> isDirectoryFunc, PatternMatcher excludeFilters, List<ElementState<T>> includedElementsSortedByRelativePath)
	{
		if (excludeFilters.IsEmpty)
			return includedElementsSortedByRelativePath;

		List<ElementState<T>> remainingElements = new(includedElementsSortedByRelativePath.Count);
		for (int i = 0; i < includedElementsSortedByRelativePath.Count; i++)
		{
			ElementState<T> state = includedElementsSortedByRelativePath[i];
			string relativePath = getRelativePathFunc(state.Element);

			if (!excludeFilters.IsMatch(relativePath))
			{
				remainingElements.Add(state);
				continue;
			}

			if (!isDirectoryFunc(state.Element))
				continue;

			// skip all children of the excluded directory, which directly follow it in the sorted list
			string directoryWithSeparator = relativePath + pathSeparator;
			while (i + 1 < includedElementsSortedByRelativePath.Count && getRelativePathFunc(includedElementsSortedByRelativePath[i + 1].Element).StartsWith(directoryWithSeparator, StringComparison.Ordinal))
				i++;
		}

		return remainingElements;
	}

	private static List<ElementState<T>> RemoveOrphanedDirectories<T>(char pathSeparator, Func<T, string> getRelativePathFunc, List<ElementState<T>> includedElementsSortedByRelativePath)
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
				string directoryWithSeparator = getRelativePathFunc(state.Element) + pathSeparator;

				// the directory stays if the next remaining entry starts with the directory including the separator
				bool hasChildren = remainingElementsInReverseOrder.Count > 0 && getRelativePathFunc(remainingElementsInReverseOrder[^1].Element).StartsWith(directoryWithSeparator, StringComparison.Ordinal);
				if (!hasChildren)
					continue;
			}

			remainingElementsInReverseOrder.Add(state);
		}

		remainingElementsInReverseOrder.Reverse();
		return remainingElementsInReverseOrder;
	}
}