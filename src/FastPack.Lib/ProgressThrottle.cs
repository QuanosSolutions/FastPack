namespace FastPack.Lib;

/// <summary>
/// Decides which of the processed item counts are reported as progress. Reporting every single item queues one
/// callback per file, although the loggers show at most one update every 100 ms.
/// </summary>
internal static class ProgressThrottle
{
	/// <summary>
	/// The maximum number of reports per operation, plus the final one. With steps of about 0.01 % the reports still
	/// match the two decimal places the loggers show.
	/// </summary>
	internal const int MaxReports = 10_000;

	/// <summary>
	/// Returns whether <paramref name="current"/> processed items out of <paramref name="total"/> are reported. Every
	/// count must be passed exactly once, e.g. the result of <see cref="System.Threading.Interlocked.Increment(ref int)"/>.
	/// The last item is always reported.
	/// </summary>
	internal static bool ShouldReport(int current, int total)
	{
		if (current >= total)
			return true;
		int step = (int)(((long)total + MaxReports - 1) / MaxReports);
		return current % step == 0;
	}
}