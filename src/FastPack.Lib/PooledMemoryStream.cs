using System;
using System.Buffers;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace FastPack.Lib;

/// <summary>
/// Memory stream that keeps its data in chunks rented from <see cref="ArrayPool{T}.Shared"/>. Growing it adds a chunk
/// instead of copying the data to a larger array, and no chunk is large enough for the large object heap.
/// The chunks are returned to the pool when the stream is disposed.
/// </summary>
internal sealed class PooledMemoryStream : Stream
{
	internal const int ChunkSize = 64 * 1024;

	private readonly List<byte[]> _chunks = new();
	private long _capacity;
	private long _length;
	private long _position;
	private bool _isDisposed;

	/// <param name="expectedLength">
	/// The expected length of the data. A small expected length rents a smaller first chunk, so streams for small
	/// files do not hold a whole chunk.
	/// </param>
	public PooledMemoryStream(long expectedLength = ChunkSize)
	{
		ArgumentOutOfRangeException.ThrowIfNegative(expectedLength);
		// The first chunk may be smaller than the others. All later chunks have exactly ChunkSize bytes.
		AddChunk((int)Math.Clamp(expectedLength, 1, ChunkSize));
	}

	public override bool CanRead => !_isDisposed;
	public override bool CanSeek => !_isDisposed;
	public override bool CanWrite => !_isDisposed;

	public override long Length
	{
		get
		{
			ThrowIfDisposed();
			return _length;
		}
	}

	public override long Position
	{
		get
		{
			ThrowIfDisposed();
			return _position;
		}
		set
		{
			ThrowIfDisposed();
			ArgumentOutOfRangeException.ThrowIfNegative(value);
			_position = value;
		}
	}

	public override int Read(byte[] buffer, int offset, int count)
	{
		ValidateBufferArguments(buffer, offset, count);
		return Read(buffer.AsSpan(offset, count));
	}

	public override int Read(Span<byte> buffer)
	{
		ThrowIfDisposed();
		int read = 0;
		while (read < buffer.Length && _position < _length)
		{
			Span<byte> source = GetChunkSpan(_position, _length);
			int count = Math.Min(source.Length, buffer.Length - read);
			source[..count].CopyTo(buffer[read..]);
			read += count;
			_position += count;
		}
		return read;
	}

	public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
	{
		ValidateBufferArguments(buffer, offset, count);
		return ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
	}

	public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
	{
		if (cancellationToken.IsCancellationRequested)
			return ValueTask.FromCanceled<int>(cancellationToken);
		return ValueTask.FromResult(Read(buffer.Span));
	}

	public override void Write(byte[] buffer, int offset, int count)
	{
		ValidateBufferArguments(buffer, offset, count);
		Write(buffer.AsSpan(offset, count));
	}

	public override void Write(ReadOnlySpan<byte> buffer)
	{
		ThrowIfDisposed();
		long end = _position + buffer.Length;
		while (_capacity < end)
			AddChunk(ChunkSize);
		// A position behind the end leaves a gap, which reads as zeros like with MemoryStream.
		if (_position > _length)
			Clear(_length, _position);

		while (!buffer.IsEmpty)
		{
			Span<byte> target = GetChunkSpan(_position, _capacity);
			int count = Math.Min(target.Length, buffer.Length);
			buffer[..count].CopyTo(target);
			buffer = buffer[count..];
			_position += count;
		}
		_length = Math.Max(_length, _position);
	}

	public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
	{
		ValidateBufferArguments(buffer, offset, count);
		return WriteAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();
	}

	public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
	{
		if (cancellationToken.IsCancellationRequested)
			return ValueTask.FromCanceled(cancellationToken);
		Write(buffer.Span);
		return ValueTask.CompletedTask;
	}

	public override async Task CopyToAsync(Stream destination, int bufferSize, CancellationToken cancellationToken)
	{
		ValidateCopyToArguments(destination, bufferSize);
		ThrowIfDisposed();
		// The chunks are written directly, without copying them into another buffer first.
		while (_position < _length)
		{
			(int chunkIndex, int chunkOffset) = GetChunkLocation(_position);
			int count = (int)Math.Min(GetChunkCapacity(chunkIndex) - chunkOffset, _length - _position);
			await destination.WriteAsync(_chunks[chunkIndex].AsMemory(chunkOffset, count), cancellationToken);
			_position += count;
		}
	}

	public override long Seek(long offset, SeekOrigin origin)
	{
		Position = origin switch {
			SeekOrigin.Begin => offset,
			SeekOrigin.Current => _position + offset,
			SeekOrigin.End => _length + offset,
			_ => throw new ArgumentOutOfRangeException(nameof(origin))
		};
		return _position;
	}

	public override void Flush()
	{
	}

	public override void SetLength(long value) => throw new NotSupportedException();

	protected override void Dispose(bool disposing)
	{
		if (!_isDisposed)
		{
			_isDisposed = true;
			foreach (byte[] chunk in _chunks)
				ArrayPool<byte>.Shared.Return(chunk);
			_chunks.Clear();
		}
		base.Dispose(disposing);
	}

	private void AddChunk(int size)
	{
		_chunks.Add(ArrayPool<byte>.Shared.Rent(size));
		_capacity += GetChunkCapacity(_chunks.Count - 1);
	}

	// The pool may return a larger array. Later chunks use only ChunkSize bytes of it, so the location of a position can be computed.
	private int GetChunkCapacity(int chunkIndex) => chunkIndex == 0 ? Math.Min(_chunks[0].Length, ChunkSize) : ChunkSize;

	private (int ChunkIndex, int ChunkOffset) GetChunkLocation(long position)
	{
		int firstChunkCapacity = GetChunkCapacity(0);
		if (position < firstChunkCapacity)
			return (0, (int)position);
		long offset = position - firstChunkCapacity;
		return ((int)(offset / ChunkSize) + 1, (int)(offset % ChunkSize));
	}

	/// <summary>Returns the part of the chunk at <paramref name="position"/> that lies before <paramref name="end"/>.</summary>
	private Span<byte> GetChunkSpan(long position, long end)
	{
		(int chunkIndex, int chunkOffset) = GetChunkLocation(position);
		int count = (int)Math.Min(GetChunkCapacity(chunkIndex) - chunkOffset, end - position);
		return _chunks[chunkIndex].AsSpan(chunkOffset, count);
	}

	private void Clear(long start, long end)
	{
		while (start < end)
		{
			Span<byte> span = GetChunkSpan(start, end);
			span.Clear();
			start += span.Length;
		}
	}

	private void ThrowIfDisposed() => ObjectDisposedException.ThrowIf(_isDisposed, this);
}