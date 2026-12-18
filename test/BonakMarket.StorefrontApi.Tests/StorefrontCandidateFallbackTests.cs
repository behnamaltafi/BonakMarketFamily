using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NUnit.Framework;
using BonakMarket.StorefrontApi.Queries;

namespace BonakMarket.Core.Tests.Catalog;

[TestFixture]
public class StorefrontCandidateFallbackTests
{
    private static readonly MethodInfo Execute = typeof(ProductCatalogQueries)
        .GetMethod("ExecuteCandidateReadAsync", BindingFlags.NonPublic | BindingFlags.Static)
        .MakeGenericMethod(typeof(int));

    private static Task<int> RunAsync(Func<Task<int>> candidate, Func<Task<int>> native,
        Func<bool> canRetry, Action onFallback, CancellationToken ct = default)
        => (Task<int>)Execute.Invoke(null, new object[] { candidate, native, canRetry, onFallback, ct });

    private static InvalidOperationException TranslationError() =>
        new(CoreStrings.TranslationFailed("fixture")) { Source = "Microsoft.EntityFrameworkCore" };

    [Test]
    public async Task SuccessfulCandidateReadDoesNotRetry()
    {
        int calls = 0;
        int result = await RunAsync(() => Task.FromResult(42), () =>
        {
            calls++;
            return Task.FromResult(0);
        }, () => true, () => Assert.Fail("Unexpected fallback"));

        Assert.That(result, Is.EqualTo(42));
        Assert.That(calls, Is.Zero);
    }

    [Test]
    public async Task TranslationFailureRetriesNativeReadExactlyOnce()
    {
        int calls = 0;
        int observations = 0;
        int result = await RunAsync(() => Task.FromException<int>(TranslationError()), () =>
        {
            calls++;
            return Task.FromResult(7);
        }, () => true, () => observations++);

        Assert.That(result, Is.EqualTo(7));
        Assert.That(calls, Is.EqualTo(1));
        Assert.That(observations, Is.EqualTo(1));
    }

    [Test]
    public void NativeFailurePropagatesWithoutAnotherRetry()
    {
        int calls = 0;
        var error = new InvalidOperationException("Native read failed.");
        var actual = Assert.ThrowsAsync<InvalidOperationException>(async () => await RunAsync(
            () => Task.FromException<int>(TranslationError()), () =>
            {
                calls++;
                return Task.FromException<int>(error);
            }, () => true, () => { }));

        Assert.That(actual, Is.SameAs(error));
        Assert.That(calls, Is.EqualTo(1));
    }

    [Test]
    public void TranslationFailureInTransactionDoesNotRetry()
    {
        var error = TranslationError();
        var actual = Assert.ThrowsAsync<InvalidOperationException>(async () => await RunAsync(
            () => Task.FromException<int>(error),
            () => { Assert.Fail("Unexpected retry"); return Task.FromResult(0); },
            () => false, () => Assert.Fail("Unexpected fallback")));

        Assert.That(actual, Is.SameAs(error));
    }

    [Test]
    public void CancellationDuringCandidateReadDoesNotRetry()
    {
        using var cancellation = new CancellationTokenSource();
        Assert.CatchAsync<OperationCanceledException>(async () => await RunAsync(() =>
        {
            cancellation.Cancel();
            return Task.FromException<int>(TranslationError());
        }, () => { Assert.Fail("Unexpected retry"); return Task.FromResult(0); },
            () => true, () => Assert.Fail("Unexpected fallback"), cancellation.Token));
    }

    [Test]
    public void UnrelatedInvalidOperationDoesNotRetry()
    {
        var error = new InvalidOperationException("Unrelated failure") { Source = "Microsoft.EntityFrameworkCore" };
        var actual = Assert.ThrowsAsync<InvalidOperationException>(async () => await RunAsync(
            () => Task.FromException<int>(error),
            () => { Assert.Fail("Unexpected retry"); return Task.FromResult(0); },
            () => true, () => Assert.Fail("Unexpected fallback")));

        Assert.That(actual, Is.SameAs(error));
    }

    [Test]
    public void TimeoutDoesNotRetry()
    {
        Assert.ThrowsAsync<TimeoutException>(async () => await RunAsync(
            () => Task.FromException<int>(new TimeoutException()),
            () => { Assert.Fail("Unexpected retry"); return Task.FromResult(0); },
            () => true, () => Assert.Fail("Unexpected fallback")));
    }
}
