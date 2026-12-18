using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using FastPack.Lib;
using FastPack.Lib.Matching;
using FastPack.Lib.Options;
using AwesomeAssertions;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
internal class FilterOrderingTests
{
	private static readonly (string Path, bool IsDirectory)[] Elements = {
		("dir1", true),
		("dir1/a.txt", false),
		("dir1-x", true),
		("dir1-x/b.txt", false),
		("dir1.x", true),
		("dir1.x/c.txt", false),
		("dir1/z.txt", false),
		("dir1/sub", true),
		("dir1/sub/d.txt", false),
		("Dir2", true),
		("Dir2/e.txt", false),
		("dir10", true),
		("dir10/f.txt", false),
	};

	[TestCase("en-US")]
	[TestCase("de-DE")]
	[TestCase("sv-SE")]
	[TestCase("")]
	public void Ensure_Directory_Include_Contains_All_Children_And_Nothing_Else(string cultureName)
	{
		CultureInfo previousCulture = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
		try
		{
			FilterOptions options = new() { FilterType = TextMatchProviderType.Glob };
			options.IncludeFilters.Add("dir1");

			List<string> result = new Filter().Apply(Elements, options, '/', e => e.Path, e => e.IsDirectory).Select(e => e.Path).ToList();

			result.Should().BeEquivalentTo("dir1", "dir1/a.txt", "dir1/z.txt", "dir1/sub", "dir1/sub/d.txt");
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}

	[TestCase("en-US")]
	[TestCase("de-DE")]
	[TestCase("")]
	public void Ensure_Directory_Exclude_Removes_All_Children_And_Nothing_Else(string cultureName)
	{
		CultureInfo previousCulture = CultureInfo.CurrentCulture;
		CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(cultureName);
		try
		{
			FilterOptions options = new() { FilterType = TextMatchProviderType.Glob };
			options.ExcludeFilters.Add("dir1");

			List<string> result = new Filter().Apply(Elements, options, '/', e => e.Path, e => e.IsDirectory).Select(e => e.Path).ToList();

			result.Should().BeEquivalentTo("dir1-x", "dir1-x/b.txt", "dir1.x", "dir1.x/c.txt", "Dir2", "Dir2/e.txt", "dir10", "dir10/f.txt");
		}
		finally
		{
			CultureInfo.CurrentCulture = previousCulture;
		}
	}
}