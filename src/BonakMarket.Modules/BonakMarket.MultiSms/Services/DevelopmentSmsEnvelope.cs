using Microsoft.Extensions.Hosting;

namespace BonakMarket.MultiSms.Services;

public sealed record DevelopmentSmsEnvelope(string Id, string Phone, string Message, DateTime CreatedOnUtc);
