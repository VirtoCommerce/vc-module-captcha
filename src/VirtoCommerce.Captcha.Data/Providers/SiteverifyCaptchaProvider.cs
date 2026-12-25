using System;
using System.Collections.Generic;
using System.Linq;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Providers;

/// <summary>
/// A provider checked with the common siteverify protocol: a form post of secret, response and remoteip, a JSON answer with success and error-codes.
/// </summary>
public abstract class SiteverifyCaptchaProvider(IHttpClientFactory httpClientFactory, IOptions<CaptchaOptions> options, ILogger logger) : ICaptchaProvider
{
    public const string HttpClientName = "VirtoCommerce.Captcha";

    // Answers that mean our own configuration is wrong: the token cannot be judged, so the request is refused as "unavailable" and the log says why
    private static readonly HashSet<string> _configurationErrors = new(StringComparer.OrdinalIgnoreCase)
    {
        "missing-input-secret", "invalid-input-secret", "sitekey-secret-mismatch", "not-using-dummy-passcode", "internal-error", "bad-request",
    };

    public abstract string Name { get; }

    public virtual bool HasScore => false;

    protected abstract string DefaultVerifyUrl { get; }

    protected virtual void AddParameters(IDictionary<string, string> parameters, CaptchaVerificationRequest request)
    {
    }

    public async Task<CaptchaVerification> VerifyAsync(CaptchaVerificationRequest request, CancellationToken cancellationToken)
    {
        if (string.IsNullOrEmpty(request.SecretKey))
        {
            logger.LogError("Captcha provider {Provider} has no secret key. Set Captcha:{Provider}:SecretKey in the application settings.", Name, Name);
            return CaptchaVerification.ProviderUnavailable("missing-input-secret");
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(Math.Max(1, options.Value.TimeoutSeconds)));

        try
        {
            var client = httpClientFactory.CreateClient(HttpClientName);
            using var content = new FormUrlEncodedContent(CreateParameters(request));
            using var response = await client.PostAsync(GetVerifyUrl(), content, timeout.Token);

            return await ReadVerificationAsync(response, timeout.Token);
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or System.Text.Json.JsonException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                throw;
            }

            logger.LogWarning(ex, "Captcha provider {Provider} could not be reached", Name);
            return CaptchaVerification.ProviderUnavailable("unreachable");
        }
    }

    private Dictionary<string, string> CreateParameters(CaptchaVerificationRequest request)
    {
        var parameters = new Dictionary<string, string>
        {
            ["secret"] = request.SecretKey,
            ["response"] = request.Token,
        };
        if (!string.IsNullOrEmpty(request.RemoteIp))
        {
            parameters["remoteip"] = request.RemoteIp;
        }
        AddParameters(parameters, request);

        return parameters;
    }

    private string GetVerifyUrl()
    {
        var verifyUrl = options.Value.GetProviderOptions(Name)?.VerifyUrl;
        return string.IsNullOrEmpty(verifyUrl) ? DefaultVerifyUrl : verifyUrl;
    }

    private async Task<CaptchaVerification> ReadVerificationAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        if (!response.IsSuccessStatusCode)
        {
            logger.LogWarning("Captcha provider {Provider} answered {StatusCode}", Name, (int)response.StatusCode);
            return CaptchaVerification.ProviderUnavailable($"http-{(int)response.StatusCode}");
        }

        var answer = await response.Content.ReadFromJsonAsync<SiteverifyAnswer>(cancellationToken) ?? new SiteverifyAnswer();
        var errorCodes = answer.ErrorCodes ?? [];

        var configurationError = errorCodes.FirstOrDefault(_configurationErrors.Contains);
        if (configurationError != null)
        {
            logger.LogError("Captcha provider {Provider} refused the check: {ErrorCode}. Check the secret and site keys.", Name, configurationError);
            return CaptchaVerification.ProviderUnavailable(configurationError);
        }

        return new CaptchaVerification
        {
            Success = answer.Success,
            Score = answer.Score,
            Action = answer.Action,
            Hostname = answer.Hostname,
            ErrorCodes = errorCodes,
        };
    }

    private sealed class SiteverifyAnswer
    {
        [JsonPropertyName("success")]
        public bool Success { get; set; }

        [JsonPropertyName("score")]
        public decimal? Score { get; set; }

        [JsonPropertyName("action")]
        public string Action { get; set; }

        [JsonPropertyName("hostname")]
        public string Hostname { get; set; }

        [JsonPropertyName("error-codes")]
        public List<string> ErrorCodes { get; set; }
    }
}
