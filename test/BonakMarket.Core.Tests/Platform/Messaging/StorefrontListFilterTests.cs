using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Linq;
using NUnit.Framework;
using BonakMarket.Core.Checkout.Orders;
using BonakMarket.Core.Identity;
using BonakMarket.Core.Catalog.Products;
using BonakMarket.StorefrontApi.Models;
using BonakMarket.StorefrontApi.Queries;

namespace BonakMarket.Core.Tests.Platform.Messaging;

[TestFixture]
public sealed class StorefrontListFilterTests
{
    [TestCase(typeof(OrderSearchRequest))]
    [TestCase(typeof(ReturnSearchRequest))]
    [TestCase(typeof(ReviewSearchRequest))]
    [TestCase(typeof(MyReviewSearchRequest))]
    [TestCase(typeof(DownloadSearchRequest))]
    [TestCase(typeof(StockSubscriptionSearchRequest))]
    [TestCase(typeof(RecurringPaymentSearchRequest))]
    [TestCase(typeof(RewardPointSearchRequest))]
    [TestCase(typeof(TopicSearchRequest))]
    [TestCase(typeof(ProductSearchRequest))]
    [TestCase(typeof(CategorySearchRequest))]
    [TestCase(typeof(BrandSearchRequest))]
    public void ListsSharePagingAndSearchValidation(Type requestType)
    {
        var request = (SearchPageRequest)Activator.CreateInstance(requestType);
        Assert.That(request.Page, Is.EqualTo(1));
        Assert.That(request.PageSize, Is.EqualTo(20));
        request.Search = new string('x', 201);
        Assert.That(IsValid(request), Is.False);
        request.Search = null;
        request.PageSize = 101;
        Assert.That(IsValid(request), Is.False);
    }

    [Test]
    public void DateRangeRejectsEqualOrReversedInstants()
    {
        var from = DateTimeOffset.Parse("2026-11-01T03:30:00+03:30");
        var request = new OrderSearchRequest { FromDateUtc = from, ToDateUtc = from.ToUniversalTime() };
        Assert.That(IsValid(request), Is.False);
        request.ToDateUtc = from.AddDays(-1);
        Assert.That(IsValid(request), Is.False);
        request.ToDateUtc = from.AddDays(1);
        Assert.That(IsValid(request), Is.True);
    }

    [Test]
    public void OrdersCombineNativeExactNumberAndUtcDateRange()
    {
        var day = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc);
        var rows = new[]
        {
            new Order { Id = 1, OrderNumber = "BM-10", CreatedOnUtc = day },
            new Order { Id = 2, OrderNumber = "BM-10", CreatedOnUtc = day.AddDays(1) },
            new Order { Id = 3, OrderNumber = "BM-100", CreatedOnUtc = day }
        }.AsQueryable();
        var filter = new OrderSearchRequest { Search = "BM-10", FromDateUtc = day, ToDateUtc = day.AddDays(1) };
        Assert.That(CommerceListQueries.FilterOrders(rows, filter).Select(x => x.Id), Is.EqualTo(new[] { 1 }));
    }

    [Test]
    public void ReviewSearchNormalizesPersianAndCombinesRating()
    {
        var rows = new[]
        {
            new ProductReview { Id = 1, Title = "كيفيت خوب", Rating = 5 },
            new ProductReview { Id = 2, Title = "کیفیت خوب", Rating = 2 },
            new ProductReview { Id = 3, Title = "other", Rating = 5 }
        }.AsQueryable();
        var filter = new ReviewSearchRequest { Search = "کیفیت", Rating = 5 };
        Assert.That(CommerceListQueries.FilterReviews(rows, filter).Select(x => x.Id), Is.EqualTo(new[] { 1 }));
        filter.Rating = 6;
        Assert.That(IsValid(filter), Is.False);
    }

    [Test]
    public void RewardDirectionAndSearchOnlyNarrowTheProvidedScope()
    {
        var rows = new[]
        {
            new RewardPointsHistory { Id = 1, CustomerId = 7, Points = 10, Message = "order" },
            new RewardPointsHistory { Id = 2, CustomerId = 7, Points = -10, Message = "order" },
            new RewardPointsHistory { Id = 3, CustomerId = 8, Points = 10, Message = "order" }
        }.AsQueryable().Where(x => x.CustomerId == 7);
        var filter = new RewardPointSearchRequest { Search = "order", IsEarned = true };
        Assert.That(CommerceListQueries.FilterRewardPoints(rows, filter).Select(x => x.Id), Is.EqualTo(new[] { 1 }));
        filter.IsEarned = false;
        Assert.That(CommerceListQueries.FilterRewardPoints(rows, filter).Select(x => x.Id), Is.EqualTo(new[] { 2 }));
    }

    [Test]
    public void ReturnsCombineExactIdAndStatus()
    {
        var rows = new[] { new ReturnCase { Id = 5, ReturnCaseStatusId = 10 },
            new ReturnCase { Id = 6, ReturnCaseStatusId = 20 } }.AsQueryable();
        var filter = new ReturnSearchRequest { Search = "5", StatusId = 10 };
        Assert.That(CommerceListQueries.FilterReturns(rows, filter).Select(x => x.Id), Is.EqualTo(new[] { 5 }));
        filter.Search = "invalid";
        Assert.That(CommerceListQueries.FilterReturns(rows, filter), Is.Empty);
    }

    [Test]
    public void Amount_sort_and_filter_require_one_historical_currency()
    {
        Assert.That(IsValid(new OrderSearchRequest { Sort = OrderSort.TotalAsc }), Is.False);
        Assert.That(IsValid(new OrderSearchRequest { CurrencyCode = "IRT", MinTotal = 10, MaxTotal = 1 }), Is.False);
        Assert.That(IsValid(new OrderSearchRequest { Sort = OrderSort.TotalAsc, CurrencyCode = "IRT" }), Is.True);
        Assert.That(IsValid(new OrderSearchRequest { Sort = (OrderSort)99 }), Is.False);
        var orders = new[]
        {
            new Order { Id = 1, OrderTotal = 2000, CurrencyRate = 0.1m, CustomerCurrencyCode = "IRT" },
            new Order { Id = 2, OrderTotal = 1000, CurrencyRate = 0.1m, CustomerCurrencyCode = "IRT" },
            new Order { Id = 3, OrderTotal = 1500, CurrencyRate = 1m, CustomerCurrencyCode = "IRR" }
        }.AsQueryable();
        var filter = new OrderSearchRequest { CurrencyCode = "IRT", MinTotal = 100, Sort = OrderSort.TotalAsc };
        Assert.That(CommerceListQueries.SortOrders(CommerceListQueries.FilterOrders(orders, filter), filter.Sort)
            .Select(x => x.Id), Is.EqualTo(new[] { 2, 1 }));
    }

    [Test]
    public void Review_and_reward_sort_have_deterministic_ties()
    {
        var reviews = new[] { new ProductReview { Id = 1, Rating = 5, HelpfulYesTotal = 3 },
            new ProductReview { Id = 2, Rating = 5, HelpfulYesTotal = 5 },
            new ProductReview { Id = 3, Rating = 1, HelpfulYesTotal = 5 } }.AsQueryable();
        Assert.That(CommerceListQueries.SortReviews(reviews, ReviewSort.RatingDesc).Select(x => x.Id), Is.EqualTo(new[] { 2, 1, 3 }));
        Assert.That(CommerceListQueries.SortReviews(reviews, ReviewSort.MostHelpful).Select(x => x.Id), Is.EqualTo(new[] { 3, 2, 1 }));
        var rewards = new[] { new RewardPointsHistory { Id = 1, Points = 10 },
            new RewardPointsHistory { Id = 2, Points = -1 }, new RewardPointsHistory { Id = 3, Points = 10 } }.AsQueryable();
        Assert.That(CommerceListQueries.SortRewards(rewards, RewardPointSort.PointsDesc).Select(x => x.Id), Is.EqualTo(new[] { 3, 1, 2 }));
    }

    private static bool IsValid(object request) =>
        Validator.TryValidateObject(request, new ValidationContext(request), new List<ValidationResult>(), true);
}
