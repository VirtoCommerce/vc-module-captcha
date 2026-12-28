using System;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using Altcha;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using VirtoCommerce.Captcha.Core;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Data.Providers;
using VirtoCommerce.Captcha.Data.Services;
using VirtoCommerce.Captcha.Web.Controllers.Api;
using VirtoCommerce.Platform.Core.Security.Captcha;
using Xunit;

namespace VirtoCommerce.Captcha.Tests;

public class AltchaCaptchaProviderTests
{
    private const string Key = "0123456789abcdef0123456789abcdef";
    private const string StoreKey = "fedcba9876543210fedcba9876543210";
    private const string Action = "requestRegistration";

    private readonly GuardFixture _fixture = new();
    private readonly AltchaCaptchaProvider _provider;

    public AltchaCaptchaProviderTests()
    {
        _fixture.Settings.Provider = ModuleConstants.Providers.Altcha;
        _fixture.Options.Altcha.SecretKey = Key;
        // Small tasks keep the tests fast
        _fixture.Options.Altcha.Cost = 1;
        _fixture.Options.Altcha.MaxAttempts = 20;
        _provider = new AltchaCaptchaProvider(Options.Create(_fixture.Options), TimeProvider.System, NullLogger<AltchaCaptchaProvider>.Instance);
        _fixture.Providers.Add(_provider);
    }

    [Fact]
    public async Task ASolvedTask_PassesOnce()
    {
        var token = Solve(_provider.CreateTask(AltchaSiteKey.Global, Action));

        Assert.Equal(CaptchaCheckStatus.Passed, await CheckAsync(token));
        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(token));
    }

    [Fact]
    public async Task ASolvedTask_WrittenInAnotherWay_IsStillTheSameTask()
    {
        var token = Solve(_provider.CreateTask(AltchaSiteKey.Global, Action));
        Assert.Equal(CaptchaCheckStatus.Passed, await CheckAsync(token));

        var json = JsonNode.Parse(Convert.FromBase64String(token));
        json["solution"]["time"] = 123;
        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Encode(json.ToJsonString())));

        json["challenge"]["parameters"]["nonce"] = json["challenge"]["parameters"]["nonce"].GetValue<string>().ToUpperInvariant();
        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Encode(json.ToJsonString())));
    }

    [Fact]
    public async Task ATaskOfAnotherOperation_IsRefused()
    {
        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Solve(_provider.CreateTask(AltchaSiteKey.Global, "sign_in_password"))));
    }

    [Fact]
    public async Task AnExpiredTask_IsRefused()
    {
        var past = new AltchaCaptchaProvider(Options.Create(_fixture.Options), new PastTimeProvider(), NullLogger<AltchaCaptchaProvider>.Instance);

        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Solve(past.CreateTask(AltchaSiteKey.Global, Action))));
    }

    [Theory]
    [InlineData("expiresAt", 99999999999)]
    [InlineData("cost", 2)]
    [InlineData("nonce", "00000000000000000000000000000000")]
    public async Task AnAlteredTask_IsRefused(string parameter, object value)
    {
        var json = JsonNode.Parse(Convert.FromBase64String(Solve(_provider.CreateTask(AltchaSiteKey.Global, Action))));
        json["challenge"]["parameters"][parameter] = JsonValue.Create(value);

        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Encode(json.ToJsonString())));
    }

    [Fact]
    public async Task AnUnsolvedTask_IsRefused()
    {
        var json = JsonNode.Parse(Convert.FromBase64String(Solve(_provider.CreateTask(AltchaSiteKey.Global, Action))));
        json["solution"]["derivedKey"] = new string('0', 64);

        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Encode(json.ToJsonString())));
    }

    [Theory]
    [InlineData("pass:1")]
    [InlineData("e30=")]
    [InlineData("bnVsbA==")]
    [InlineData("W10=")]
    [InlineData("eyJjaGFsbGVuZ2UiOnsicGFyYW1ldGVycyI6e30sInNpZ25hdHVyZSI6IngifSwic29sdXRpb24iOnt9fQ==")]
    public async Task Junk_IsRefused_NotAnError(string token)
    {
        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(token));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("too-short")]
    public async Task WithoutAUsableKey_NoTaskIsIssued_AndNoTokenPasses(string key)
    {
        var token = Solve(_provider.CreateTask(AltchaSiteKey.Global, Action));
        _fixture.Options.Altcha.SecretKey = key;

        Assert.Null(_provider.CreateTask(AltchaSiteKey.Global, Action));
        Assert.Equal(CaptchaCheckStatus.Unavailable, await CheckAsync(token));
    }

    [Fact]
    public async Task AStoreWithItsOwnKey_IsNamedInTheSiteKey_AndTakesOnlyItsOwnTasks()
    {
        _fixture.Options.Stores["B2B-store"] = new() { [ModuleConstants.Providers.Altcha] = new CaptchaProviderOptions { SecretKey = StoreKey } };
        _fixture.Settings.StoreId = "B2B-store";
        var refusal = await _fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal("altcha:B2B-store", refusal.SiteKey);
        Assert.Equal(CaptchaCheckStatus.Invalid, await CheckAsync(Solve(_provider.CreateTask(AltchaSiteKey.Global, Action))));
        Assert.Equal(CaptchaCheckStatus.Passed, await CheckAsync(Solve(_provider.CreateTask(refusal.SiteKey, Action))));
    }

    [Fact]
    public async Task ARefusal_CarriesASiteKey_SoTheClientsShowTheCheck()
    {
        var refusal = await _fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken);

        Assert.Equal(CaptchaCheckStatus.Required, refusal.Status);
        Assert.Equal(AltchaSiteKey.Global, refusal.SiteKey);
    }

    [Fact]
    public void TheEndpoint_IssuesATask_OnlyForAPlainOperationName_AndWhileCaptchaIsEnabled()
    {
        var controller = new AltchaController(_provider, Options.Create(_fixture.Options));

        Assert.Equal("application/json", Assert.IsType<ContentResult>(controller.GetChallenge(Action, "altcha")).ContentType);
        Assert.IsType<ContentResult>(controller.GetChallenge(Action, "altcha:no-such-store"));
        Assert.IsType<BadRequestResult>(controller.GetChallenge(null));
        Assert.IsType<BadRequestResult>(controller.GetChallenge("sign-in:password"));
        Assert.IsType<BadRequestResult>(controller.GetChallenge(new string('a', 33)));

        _fixture.Options.Enabled = false;
        Assert.IsType<NotFoundResult>(controller.GetChallenge(Action));
    }

    private static CaptchaRequest Registration() => new() { Operation = Action, ScopeType = "Store", ScopeId = "B2B-store", Subject = "buyer@example.com" };

    private async Task<CaptchaCheckStatus> CheckAsync(string token)
    {
        _fixture.WithToken(token);
        return (await _fixture.CreateGuard().CheckAsync(Registration(), TestContext.Current.CancellationToken)).Status;
    }

    private static string Solve(string task)
    {
        var challenge = JsonSerializer.Deserialize<Challenge>(task, AltchaJson.SerializerOptions);
        var solution = AltchaPow.SolveChallenge(new SolveChallengeOptions { Challenge = challenge }, TestContext.Current.CancellationToken);
        return Encode(JsonSerializer.Serialize(new Payload { Challenge = challenge, Solution = solution }, AltchaJson.SerializerOptions));
    }

    private static string Encode(string json) => Convert.ToBase64String(Encoding.UTF8.GetBytes(json));

    private sealed class PastTimeProvider : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => DateTimeOffset.UtcNow.AddHours(-1);
    }
}
