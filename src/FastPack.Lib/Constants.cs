using System;

namespace FastPack.Lib;

public static class Constants
{
	public const ulong FastpackSignature = 5423250189552140614; // F A S T P A C K
	public const int FastpackSignatureSize = sizeof(ulong);
	public const int FastpackFileVersionSize = sizeof(ushort);
	public const int FastpackFileDataIndex = FastpackSignatureSize + FastpackFileVersionSize;
	public const char FastpackManifestDirectorySeparatorChar = '/';
	public const int BufferSize = 4096;
	/// <summary>Buffer size for streams that read or write large sequential blocks (archive data, manifest, file contents).</summary>
	internal const int LargeBufferSize = 1024 * 1024;
	public static bool OpenFileStreamsAsync = true;
	public static ushort CurrentManifestVersion = 1;

	/// <summary>Initial capacity for a memory stream that receives about <paramref name="length"/> bytes.</summary>
	internal static int GetMemoryStreamCapacity(long length) => (int)Math.Clamp(length, 0, Array.MaxLength);

	/// <summary>
	/// Returns a buffer size between <see cref="BufferSize"/> and <see cref="LargeBufferSize"/> that fits the given
	/// length, so that small reads don't allocate a large buffer and large reads need fewer system calls.
	/// </summary>
	internal static int GetBufferSize(long length) => (int)Math.Clamp(length, BufferSize, LargeBufferSize);
}