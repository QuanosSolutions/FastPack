using System.Text;

namespace FastPack.Benchmarks.EndToEnd;

public enum Scenario
{
	/// <summary>20,000 files between 200 bytes and 16 KiB in 200 directories, ~25 % duplicates.</summary>
	ManySmallFiles,
	/// <summary>6 files of 48 MiB (half compressible, half random) plus 2 duplicates.</summary>
	FewLargeFiles,
	/// <summary>200 files between 200 bytes and 16 KiB, each stored 50 times in different directories (10,000 files).</summary>
	ManyDuplicates,
	/// <summary>1,000 files between 32 KiB and 1 MiB (two thirds compressible, one third random) in 20 directories.</summary>
	MediumFiles
}

/// <summary>
/// Creates deterministic benchmark input data below the temp directory. The data is created once
/// and reused by later runs (a marker file indicates a complete data set).
/// </summary>
internal static class BenchmarkData
{
	private const string DataVersion = "v1";
	private static readonly string[] Words = ["fastpack", "archive", "deduplication", "compression", "build", "artifact", "manifest", "stream", "<xml>", "</xml>", "{ \"key\": 42 }", "lorem", "ipsum", "dolor", "\r\n"];

	public static string RootDirectory { get; } = Path.Combine(Path.GetTempPath(), "FastPack.Benchmarks", DataVersion);

	public static string GetSourceDirectory(Scenario scenario) => EnsureCreated(scenario.ToString(), directory => Create(scenario, directory, modified: false));

	/// <summary>Same as <see cref="GetSourceDirectory"/> with added, removed and changed files (used for diff benchmarks).</summary>
	public static string GetModifiedSourceDirectory(Scenario scenario) => EnsureCreated(scenario + "-Modified", directory => Create(scenario, directory, modified: true));

	public static string CreateEmptyWorkDirectory(string name)
	{
		string directory = Path.Combine(RootDirectory, "work", name + "-" + Guid.NewGuid().ToString("N"));
		Directory.CreateDirectory(directory);
		return directory;
	}

	public static void DeleteDirectory(string directory)
	{
		if (Directory.Exists(directory))
			Directory.Delete(directory, true);
	}

	private static string EnsureCreated(string name, Action<string> create)
	{
		string directory = Path.Combine(RootDirectory, name);
		string marker = directory + ".complete";
		if (File.Exists(marker))
			return directory;

		DeleteDirectory(directory);
		Directory.CreateDirectory(directory);
		create(directory);
		File.WriteAllText(marker, DateTime.UtcNow.ToString("O"));
		return directory;
	}

	private static void Create(Scenario scenario, string directory, bool modified)
	{
		switch (scenario)
		{
			case Scenario.ManySmallFiles:
				CreateManySmallFiles(directory, modified);
				break;
			case Scenario.FewLargeFiles:
				CreateFewLargeFiles(directory, modified);
				break;
			case Scenario.ManyDuplicates:
				CreateManyDuplicates(directory, modified);
				break;
			case Scenario.MediumFiles:
				CreateMediumFiles(directory, modified);
				break;
			default:
				throw new ArgumentOutOfRangeException(nameof(scenario), scenario, null);
		}
	}

	private static void CreateManySmallFiles(string directory, bool modified)
	{
		Random random = new(4711);
		List<byte[]> duplicateSources = Enumerable.Range(0, 50).Select(_ => CreateCompressibleContent(random, random.Next(200, 16 * 1024))).ToList();
		for (int i = 0; i < 20_000; i++)
		{
			byte[] content = i % 4 == 0 ? duplicateSources[random.Next(duplicateSources.Count)] : CreateCompressibleContent(random, random.Next(200, 16 * 1024));
			if (modified && i % 100 == 1)
				continue; // removed
			if (modified && i % 100 == 3)
				content = CreateCompressibleContent(random, content.Length + 17); // changed size

			WriteFile(Path.Combine(directory, $"module{i % 40:D2}", $"part{i % 5}", $"file{i:D5}.dat"), content);
		}

		if (modified)
		{
			for (int i = 0; i < 100; i++)
				WriteFile(Path.Combine(directory, "added", $"part{i % 10}", $"new{i:D4}.dat"), CreateCompressibleContent(random, random.Next(200, 16 * 1024)));
		}
	}

	private static void CreateFewLargeFiles(string directory, bool modified)
	{
		Random random = new(815);
		const int size = 48 * 1024 * 1024;
		for (int i = 0; i < 6; i++)
		{
			byte[] content = i % 2 == 0 ? CreateCompressibleContent(random, size) : CreateRandomContent(random, size);
			if (modified && i == 0)
				content = CreateCompressibleContent(random, size + 1);
			WriteFile(Path.Combine(directory, $"large{i}.bin"), content);
			if (i < 2)
				WriteFile(Path.Combine(directory, "copies", $"large{i}-copy.bin"), content);
		}
	}

	private static void CreateManyDuplicates(string directory, bool modified)
	{
		Random random = new(1213);
		for (int source = 0; source < 200; source++)
		{
			byte[] content = CreateCompressibleContent(random, random.Next(200, 16 * 1024));
			for (int copy = 0; copy < 50; copy++)
			{
				if (modified && copy == 0 && source % 10 == 0)
					continue; // removed
				WriteFile(Path.Combine(directory, $"copy{copy:D2}", $"group{source % 10}", $"file{source:D3}.dat"), content);
			}
		}
	}

	private static void CreateMediumFiles(string directory, bool modified)
	{
		Random random = new(2342);
		for (int i = 0; i < 1_000; i++)
		{
			int size = random.Next(32 * 1024, 1024 * 1024);
			byte[] content = i % 3 == 2 ? CreateRandomContent(random, size) : CreateCompressibleContent(random, size);
			if (modified && i % 100 == 1)
				continue; // removed
			WriteFile(Path.Combine(directory, $"dir{i % 20:D2}", $"file{i:D4}.bin"), content);
		}
	}

	private static void WriteFile(string path, byte[] content)
	{
		Directory.CreateDirectory(Path.GetDirectoryName(path)!);
		File.WriteAllBytes(path, content);
	}

	private static byte[] CreateRandomContent(Random random, int size)
	{
		byte[] data = new byte[size];
		random.NextBytes(data);
		return data;
	}

	internal static byte[] CreateCompressibleContent(Random random, int size)
	{
		byte[] data = new byte[size];
		int position = 0;
		while (position < size)
		{
			string word = random.Next(8) == 0 ? random.Next().ToString("X") : Words[random.Next(Words.Length)];
			int written = Encoding.ASCII.GetBytes(word.AsSpan(0, Math.Min(word.Length, size - position)), data.AsSpan(position));
			position += written;
			if (position < size)
				data[position++] = (byte)' ';
		}
		return data;
	}
}