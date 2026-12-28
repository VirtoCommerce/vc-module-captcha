using System.Collections.Generic;
using System.Diagnostics.Metrics;

namespace VirtoCommerce.Captcha.Data.Services;

/// <summary>
/// The captcha.validations counter: one per protected request, tagged with operation, result, mode and provider.
/// </summary>
public sealed class CaptchaMetrics
{
    public const string MeterName = "VirtoCommerce.Captcha";

    private readonly Counter<long> _validations;

    public CaptchaMetrics(IMeterFactory meterFactory)
    {
        var meter = meterFactory.Create(MeterName);
        _validations = meter.CreateCounter<long>("captcha.validations", unit: "{request}", description: "Protected requests checked by the captcha guard");
    }

    public void Record(string operation, string result, string mode, string provider)
    {
        _validations.Add(1,
            new KeyValuePair<string, object>("operation", operation),
            new KeyValuePair<string, object>("result", result),
            new KeyValuePair<string, object>("mode", mode),
            new KeyValuePair<string, object>("provider", provider));
    }
}
