using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using FastPack.Lib;
using FastPack.Lib.TypeExtensions;
using FastPack.TestFramework.Common;
using NUnit.Framework;

namespace FastPack.Tests.FastPack.Lib;

[TestFixture]
public class LimitParallelProducerConsumerTests
{
	[Test]
	public async Task TestProcessData()
	{
		int sum = 0;
		int amountOfNumbers = 21;
		int limit = 200;
		List<ParallelProducerConsumerTestItem> numbers = new(amountOfNumbers);
		for (int i = 1; i < amountOfNumbers; i++)
			numbers.Add(new ParallelProducerConsumerTestItem { Value = i, Size = 10 * i });
		int currentSize = 0;
		int expected = numbers.Sum(x => x.Value);
		await LimitParallelProducerConsumer.ProcessData<ParallelProducerConsumerTestItem, ParallelProducerConsumerTestItem, int>(numbers,
			async i =>
			{
				await Task.Delay(i.Value);
				// Console.WriteLine($"Produce: {i.Value}");
				return i.ToIEnumerable();
			},
			async i =>
			{
				await Task.Delay(i.Size);
				// Console.WriteLine($"Consume: {i.Value}");
				sum += i.Value;
			},
			(items, current) =>
			{
				int size = items.Sum(x => x.Size);
				// Console.WriteLine(size);
				return size + current.Size <= limit;
			},
			source => source.Value.ToIEnumerable(),
			produced => produced.Value,
			Environment.ProcessorCount,
			1);
		sum.Should().Be(expected);
		currentSize.Should().Be(0);
	}

	[Test]
	public async Task TestProcessData_ManyConsumersOneProducer()
	{
		int sum = 0;
		int amountOfNumbers = 21;
		int limit = 200;
		List<ParallelProducerConsumerTestItem> numbers = new(amountOfNumbers);
		for (int i = 1; i < amountOfNumbers; i++)
			numbers.Add(new ParallelProducerConsumerTestItem { Value = i, Size = 10 * i });
		int currentSize = 0;
		int expected = numbers.Sum(x => x.Value);
		await LimitParallelProducerConsumer.ProcessData<ParallelProducerConsumerTestItem, ParallelProducerConsumerTestItem, int>(numbers,
			async i =>
			{
				await Task.Delay(i.Value);
				// Console.WriteLine($"Produce: {i.Value}");
				return i.ToIEnumerable();
			},
			async i =>
			{
				await Task.Delay(i.Size);
				// Console.WriteLine($"Consume: {i.Value}");
				Interlocked.Add(ref sum, i.Value);
			},
			(items, current) =>
			{
				int size = items.Sum(x => x.Size);
				// Console.WriteLine(size);
				return size + current.Size <= limit;
			},
			source => source.Value.ToIEnumerable(),
			produced => produced.Value,
			1,
			Environment.ProcessorCount);
		sum.Should().Be(expected);
		currentSize.Should().Be(0);
	}

	[TestCase(1)]
	[TestCase(4)]
	public async Task TestProcessData_Never_Exceeds_Limit_And_Consumes_All_Items(int consumers)
	{
		const int limit = 1000;
		Random random = new(42);
		List<ParallelProducerConsumerTestItem> items = Enumerable.Range(1, 2000)
			.Select(i => new ParallelProducerConsumerTestItem { Value = i, Size = random.Next(1, 300) }).ToList();

		long inFlightSize = 0;
		long maxInFlightSize = 0;
		ConcurrentBag<int> consumed = new();

		await LimitParallelProducerConsumer.ProcessData<ParallelProducerConsumerTestItem, ParallelProducerConsumerTestItem, int>(items,
			async i =>
			{
				long current = Interlocked.Add(ref inFlightSize, i.Size);
				long observedMax;
				while (current > (observedMax = Interlocked.Read(ref maxInFlightSize)) && Interlocked.CompareExchange(ref maxInFlightSize, current, observedMax) != observedMax)
				{
				}
				await Task.Yield();
				return i.ToIEnumerable();
			},
			async i =>
			{
				await Task.Yield();
				consumed.Add(i.Value);
				Interlocked.Add(ref inFlightSize, -i.Size);
			},
			(inProduction, current) => inProduction.Sum(x => x.Size) + current.Size <= limit,
			source => source.Value.ToIEnumerable(),
			produced => produced.Value,
			Environment.ProcessorCount,
			consumers);

		consumed.Should().BeEquivalentTo(items.Select(i => i.Value));
		maxInFlightSize.Should().BeLessThanOrEqualTo(limit);
		Interlocked.Read(ref inFlightSize).Should().Be(0);
	}
}