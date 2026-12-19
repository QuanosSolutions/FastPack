using System;
using System.Buffers;
using System.IO;
using System.IO.Hashing;
using System.Threading.Tasks;

namespace FastPack.Lib.Hashing;

// ReSharper disable once InconsistentNaming
public class XXHashProvider : IHashProvider
{
	// Reduces hashing time by ~40% on NTFS NVME disk compared to default of 8KiB
	private const int HashBufferSize = 512 * 1024;
	public async Task<string> CalculateHash(Stream stream)
	{
		XxHash64 hash = new();
		byte[] buffer = ArrayPool<byte>.Shared.Rent(HashBufferSize);
		try
		{
			int read;
			while ((read = await stream.ReadAsync(buffer.AsMemory(0, HashBufferSize))) > 0)
				hash.Append(buffer.AsSpan(0, read));
		}
		finally
		{
			ArrayPool<byte>.Shared.Return(buffer);
		}
		return hash.GetCurrentHashAsUInt64().ToString();
	}

	public string HashBytesToString(ReadOnlySpan<byte> bytes)
	{
		return BitConverter.ToUInt64(bytes).ToString();
	}

	public byte[] HashStringToBytes(ReadOnlySpan<char> chars)
	{
		return BitConverter.GetBytes(ulong.Parse(chars));
	}

	public int GetHashSizeInBytes()
	{
		return sizeof(ulong);
	}
}