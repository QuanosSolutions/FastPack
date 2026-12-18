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
		ConcurrentDictionary<TId, TSource> productionDictionary = new();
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
						if (productionDictionary.TryAdd(id, source))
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
				if (productionDictionary.TryRemove(getProducedIdFunc(produced), out TSource source))
					Interlocked.Add(ref currentSize, -getSourceSizeFunc(source));

				// Only signal if the signal is not already set. Releasing a full semaphore throws, and throwing
				// (and catching) an exception for every consumed item is expensive.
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