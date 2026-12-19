using System;
using System.Collections.Generic;
using System.Linq;
using FastPack.Lib;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;
using AwesomeAssertions;
using Moq;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
internal class FilterLiteralPatternTests
{
	private const char PathSeparator = '/';

	private static readonly (string Path, bool IsDirectory)[] Elements = {
		("dir1", true),
		("dir1/file1.txt", false),
		("dir1/File2.TXT", false),
		("dir1/sub", true),
		("dir1/sub/file3.bin", false),
		("dir1/sub/file 4 (copy).bin", false),
		("dir1-other", true),
		("dir1-other/file1.txt", false),
		("dir2", true),
		("dir2/file1.txt", false),
		("dir2/\u00e4\u00f6\u00fc.txt", false),
		("root.txt", false),
	};

	private static IEnumerable<TestCaseData> GetPatternSets()
	{
		yield return new TestCaseData(new[] { "dir1/file1.txt", "dir2/file1.txt" }, Array.Empty<string>()).SetName("Literal includes");
		yield return new TestCaseData(new[] { "dir1\\sub\\file3.bin", "DIR1/FILE1.TXT", "dir1/file 4 (copy).bin" }, Array.Empty<string>()).SetName("Literal includes with backslashes and other casing");
		yield return new TestCaseData(new[] { "dir1/sub/file 4 (copy).bin", "dir2/\u00c4\u00d6\u00dc.txt", "root.txt" }, Array.Empty<string>()).SetName("Literal includes with spaces, parentheses and umlauts");
		yield return new TestCaseData(new[] { "dir1", "dir2/file1.txt" }, new[] { "dir1/sub", "dir1/file1.txt" }).SetName("Literal includes and excludes with directories");
		yield return new TestCaseData(new[] { "dir1/*.txt", "dir2/file1.txt" }, new[] { "dir1/File2.TXT" }).SetName("Mixed literal and wildcard patterns");
		yield return new TestCaseData(Array.Empty<string>(), new[] { "dir1-other/file1.txt", "dir1/sub/file3.bin", "**/file1.txt" }).SetName("Literal and wildcard excludes only");
		yield return new TestCaseData(new[] { "dir1/file[12].txt", "dir?/file1.txt", "{dir1,dir2}/file1.txt" }, Array.Empty<string>()).SetName("Patterns with glob special characters");
		yield return new TestCaseData(new[] { "/dir1/file1.txt", "dir1//file1.txt", "dir1/file1.txt/" }, Array.Empty<string>()).SetName("Literal patterns with unusual separators");
	}

	[TestCaseSource(nameof(GetPatternSets))]
	public void Ensure_Literal_Patterns_Match_Exactly_Like_Glob_Patterns(string[] includes, string[] excludes)
	{
		foreach (bool caseInsensitive in new[] { false, true })
		{
			FilterOptions options = new() { FilterType = TextMatchProviderType.Glob, FilterCaseInsensitive = caseInsensitive };
			options.IncludeFilters.AddRange(includes);
			options.ExcludeFilters.AddRange(excludes);

			List<string> expected = Apply(new GlobOnlyTextMatchProvider(), options);
			List<string> actual = Apply(new GlobTextMatchProvider(), options);

			actual.Should().Equal(expected, $"case insensitive: {caseInsensitive}");
		}
	}

	private static List<string> Apply(ITextMatchProvider provider, FilterOptions options)
	{
		Mock<ITextMatchProviderFactory> factoryMock = new();
		factoryMock.Setup(f => f.GetProvider(TextMatchProviderType.Glob)).Returns(provider);
		Filter filter = new() { TextMatchProviderFactory = factoryMock.Object };
		return filter.Apply(Elements, options, PathSeparator, e => e.Path, e => e.IsDirectory).Select(e => e.Path).ToList();
	}

	// Matches every pattern with the glob implementation and does not offer the exact match shortcut.
	private sealed class GlobOnlyTextMatchProvider : ITextMatchProvider
	{
		private readonly GlobTextMatchProvider _inner = new();

		public bool IsMatch(string text, string pattern, bool caseSensitive) => _inner.IsMatch(text, pattern, caseSensitive);
		public bool IsPatternValid(string pattern) => _inner.IsPatternValid(pattern);
		public IEnumerable<string> NormalizePathFilters(IEnumerable<string> paths, char desiredPathSeparator) => _inner.NormalizePathFilters(paths, desiredPathSeparator);
	}
}