using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Altcha;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Core.Services;

namespace VirtoCommerce.Captcha.Data.Providers;

/// <summary>
/// ALTCHA (https://altcha.org), proof of work without a third-party service: the platform issues a signed task, the browser solves it,
/// and the platform checks the signature and the answer. The task is bound to one operation and works for a limited time.
/// It makes mass requests expensive but does not tell a person from a bot.
/// </summary>
public class AltchaCaptchaProvider(IOptions<CaptchaOptions> options, TimeProvider timeProvider, ILogger<AltchaCaptchaProvider> logger) : ICaptchaProvider
{
    private const string Algorithm = "PBKDF2/SHA-256";
    private const string ActionKey = "action";

    // A solved task takes about 700 characters
    private const int MaxTokenLength = 4096;

    public string Name => ModuleConstants.Providers.Altcha;

    public bool HasScore => false;

    public bool IsActionRequired => true;

    public string GetSecretKey(string storeId) => options.Value.GetProviderOptions(Name, storeId)?.SecretKey;

    public string GetSiteKey(string configuredSiteKey, string storeId) => AltchaSiteKey.Create(options.Value, storeId);

    public string GetProblem(string siteKey, string storeId)
    {
        var secretKey = GetSecretKey(storeId);
        if (string.IsNullOrWhiteSpace(secretKey))
        {
            return "the provider Altcha has no key to sign its tasks. Set Captcha:Altcha:SecretKey in the application settings and restart the platform.";
        }

        return IsUsable(secretKey)
            ? null
            : $"the key in Captcha:Altcha:SecretKey is too short. Set at least {AltchaOptions.MinSecretKeyLength} random characters and restart the platform.";
    }

    /// <summary>
    /// A new task for the operation as JSON for the widget, or null when ALTCHA has no usable key.
    /// </summary>
    public string CreateTask(string siteKey, string action)
    {
        var secretKey = GetSecretKey(AltchaSiteKey.GetStoreId(siteKey));
        if (!IsUsable(secretKey))
        {
            return null;
        }

        var settings = options.Value.Altcha;
        var maxAttempts = Math.Max(2, settings.MaxAttempts);
        var challenge = AltchaPow.CreateChallenge(new CreateChallengeOptions
        {
            Algorithm = Algorithm,
            Cost = Math.Max(1, settings.Cost),
            // The answer is chosen here, so the work has a known upper limit instead of an unlucky browser searching for minutes
            Counter = RandomNumberGenerator.GetInt32(maxAttempts / 2, maxAttempts),
            ExpiresAt = timeProvider.GetUtcNow().AddSeconds(Math.Max(1, settings.LifetimeSeconds)),
            Data = new Dictionary<string, object> { [ActionKey] = action },
            HmacSignatureSecret = secretKey,
            HmacKeySignatureSecret = AltchaSecrets.DeriveHmacKeySecret(secretKey),
        });

        return JsonSerializer.Serialize(challenge, AltchaJson.SerializerOptions);
    }

    public Task<CaptchaVerification> VerifyAsync(CaptchaVerificationRequest request, CancellationToken cancellationToken)
    {
        return Task.FromResult(Verify(request));
    }

    private CaptchaVerification Verify(CaptchaVerificationRequest request)
    {
        if (!IsUsable(request.SecretKey))
        {
            logger.LogError("Captcha provider Altcha has no key of at least {Length} characters. Set Captcha:Altcha:SecretKey in the application settings.", AltchaOptions.MinSecretKeyLength);
            return CaptchaVerification.ProviderUnavailable("missing-input-secret");
        }

        var payload = Parse(request.Token);
        if (!IsComplete(payload))
        {
            return CaptchaVerification.Failed("invalid-input-response");
        }

        var result = VerifySolution(payload, request.SecretKey);
        if (result?.Verified != true)
        {
            return CaptchaVerification.Failed(result?.Expired == true ? "timeout-or-duplicate" : "invalid-input-response");
        }

        var parameters = payload.Challenge.Parameters;
        var action = GetAction(parameters);
        // Every task of ours has an expiry and an action
        if (parameters.ExpiresAt == null || action == null)
        {
            return CaptchaVerification.Failed("invalid-input-response");
        }

        return new CaptchaVerification
        {
            Success = true,
            Action = action,
            // The same answer can be written in many ways, the signed nonce cannot
            TokenId = $"{Name}:{parameters.Nonce.ToLowerInvariant()}",
            TokenLifetime = DateTimeOffset.UnixEpoch.AddSeconds(parameters.ExpiresAt.Value + 1) - timeProvider.GetUtcNow(),
        };
    }

    private static bool IsComplete(Payload payload)
    {
        return payload?.Challenge?.Parameters != null &&
               payload.Solution != null &&
               !string.IsNullOrEmpty(payload.Challenge.Signature);
    }

    /// <summary>
    /// Null when the parameters of the task are made up.
    /// </summary>
    private static VerifySolutionResult VerifySolution(Payload payload, string secretKey)
    {
        try
        {
            return AltchaPow.VerifySolution(new VerifySolutionOptions
            {
                Challenge = payload.Challenge,
                Solution = payload.Solution,
                HmacSignatureSecret = secretKey,
                HmacKeySignatureSecret = AltchaSecrets.DeriveHmacKeySecret(secretKey),
            });
        }
        catch (AltchaException)
        {
            return null;
        }
    }

    private static string GetAction(ChallengeParameters parameters)
    {
        return parameters.Data != null && parameters.Data.TryGetValue(ActionKey, out var action) && action.ValueKind == JsonValueKind.String
            ? action.GetString()
            : null;
    }

    private static Payload Parse(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<Payload>(Convert.FromBase64String(token), AltchaJson.SerializerOptions);
        }
        catch (Exception ex) when (ex is FormatException or JsonException)
        {
            return null;
        }
    }

    private static bool IsUsable(string secretKey) => secretKey?.Length >= AltchaOptions.MinSecretKeyLength;
}
