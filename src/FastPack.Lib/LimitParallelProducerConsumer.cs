using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace FastPack.Lib;

internal static class LimitParallelProducerConsumer
{
	/// <summary>
	/// Produces items in parallel and consumes them, while the summed size of all items that are in production
	/// or waiting for consumption never exceeds <paramref name="maxSize"/>. A source is only produced if
	/// <c>currentSize + getSourceSizeFunc(source) &lt;= maxSize</c>; otherwise production waits until items were consumed.
	/// </summary>
	public static async Task ProcessData<TSource, TProduced, TId>(IEnumerable<TSource> sourceList,
		Func<TSource, Task<IEnumerable<TProduced>>> produceFunc,
		Func<TProduced, Task> consumeFunc,
		Func<TSource, long> getSourceSizeFunc,
		long maxSize,
		Func<TSource, IEnumerable<TId>> getSourceIdFunc,
		Func<TProduced, TId> getProducedIdFunc,
		int maxDegreeOfProducerParallelism,
		int maxDegreeOfConsumerParallelism)
	{
		// Maps each in-flight id to the size that was added for it, so removing an entry subtracts exactly what was added,
		// even if getSourceSizeFunc would return a different value later.
		ConcurrentDictionary<TId, long> productionDictionary = new();
		// Sum of the sizes of all entries in productionDictionary. Maintained incrementally, because summing up the
		// dictionary for every produced item is O(n) and makes producing many small items quadratic.
		long currentSize = 0;
		SemaphoreSlim throttleSemaphore = new(1, 1);
		SemaphoreSlim signalConsumeSemaphore = new(0, 1);
		await ParallelProducerConsumer.ProcessData(sourceList,
			async source =>
			{
				long sourceSize = getSourceSizeFunc(source);
				await throttleSemaphore.WaitAsync();
				try
				{
					while (Interlocked.Read(ref currentSize) + sourceSize > maxSize)
						await signalConsumeSemaphore.WaitAsync();

					foreach (TId id in getSourceIdFunc(source))
					{
						if (productionDictionary.TryAdd(id, sourceSize))
							Interlocked.Add(ref currentSize, sourceSize);
					}
				}
				finally
				{
					throttleSemaphore.Release();
				}

				return await produceFunc(source);
			},
			async produced =>
			{
				await consumeFunc(produced);
				if (productionDictionary.TryRemove(getProducedIdFunc(produced), out long size))
					Interlocked.Add(ref currentSize, -size);

				// Only signal if the signal is not already set. Releasing a full semaphore throws, and throwing
				// (and catching) an exception for every consumed item is expensive.
				// Skipping the release cannot lose a wake-up: currentSize is decremented above, before CurrentCount is
				// checked. A producer that takes a stale signal therefore re-reads a total that already includes this
				// decrement, and a producer that waits afterwards consumes the signal that is still set.
				if (signalConsumeSemaphore.CurrentCount != 0)
					return;
				try
				{
					signalConsumeSemaphore.Release();
				}
				catch (SemaphoreFullException)
				{
					// another consumer signaled concurrently, which is fine
				}
			},
			maxDegreeOfProducerParallelism,
			maxDegreeOfConsumerParallelism);
	}
}