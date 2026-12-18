using System.Linq;
using FastPack.Lib;
using AwesomeAssertions;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
internal class ProgressThrottleTests
{
	[TestCase(1)]
	[TestCase(100)]
	[TestCase(ProgressThrottle.MaxReports)]
	public void Ensure_Every_Item_Is_Reported_For_Small_Totals(int total)
	{
		Enumerable.Range(1, total).All(current => ProgressThrottle.ShouldReport(current, total)).Should().BeTrue();
	}

	[TestCase(ProgressThrottle.MaxReports + 1)]
	[TestCase(2 * ProgressThrottle.MaxReports)]
	[TestCase(100_000)]
	[TestCase(1_234_567)]
	public void Ensure_Large_Totals_Are_Reported_In_Steps_And_At_The_End(int total)
	{
		int[] reported = Enumerable.Range(1, total).Where(current => ProgressThrottle.ShouldReport(current, total)).ToArray();

		reported.Length.Should().BeInRange(ProgressThrottle.MaxReports / 2, ProgressThrottle.MaxReports + 1);
		reported.Last().Should().Be(total);
		int step = (total + ProgressThrottle.MaxReports - 1) / ProgressThrottle.MaxReports;
		reported.Zip(reported.Skip(1), (a, b) => b - a).Should().OnlyContain(gap => gap <= step);
	}
}