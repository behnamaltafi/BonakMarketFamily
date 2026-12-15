using BonakMarket.MultiSms.Services;

namespace BonakMarket.MultiSms.Models;

public sealed record SmsLastTest(string Status, string Provider, DateTime CreatedOnUtc, int MessageId);
