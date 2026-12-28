using System;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Moq;
using VirtoCommerce.Captcha.Core.Models;
using VirtoCommerce.Captcha.Data.Providers;
using Xunit;

namespace VirtoCommerce.Captcha.Tests;

public class SiteverifyCaptchaProviderTests
{
    [Fact]
    public async Task Success_IsPassedThrough_WithScoreAndAction()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true,"score":0.8,"action":"requestRegistration","hostname":"shop.example"}""");

        var result = await CreateReCaptcha(handler).VerifyAsync(Request(), TestContext.Current.CancellationToken);

        Assert.True(result.Success);
        Assert.Equal(0.8m, result.Score);
        Assert.Equal("requestRegistration", result.Action);
        Assert.Contains("secret=secret-1", handler.Body);
        Assert.Contains("remoteip=203.0.113.7", handler.Body);
    }

    [Theory]
    [InlineData("invalid-input-response", false)]
    [InlineData("timeout-or-duplicate", false)]
    [InlineData("invalid-input-secret", true)]
    [InlineData("internal-error", true)]
    public async Task ErrorCodes_AreSplitIntoRejectedTokens_AndOurOwnMisconfiguration(string code, bool unavailable)
    {
        var handler = new StubHandler(HttpStatusCode.OK, $$"""{"success":false,"error-codes":["{{code}}"]}""");

        var result = await CreateTurnstile(handler).VerifyAsync(Request(), TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.Equal(unavailable, result.Unavailable);
    }

    [Fact]
    public async Task ServerError_IsUnavailable()
    {
        var result = await CreateTurnstile(new StubHandler(HttpStatusCode.BadGateway, "")).VerifyAsync(Request(), TestContext.Current.CancellationToken);

        Assert.True(result.Unavailable);
    }

    [Fact]
    public async Task NetworkError_IsUnavailable()
    {
        var result = await CreateTurnstile(new StubHandler(new HttpRequestException("down"))).VerifyAsync(Request(), TestContext.Current.CancellationToken);

        Assert.True(result.Unavailable);
    }

    [Fact]
    public async Task MissingSecret_IsUnavailable_WithoutCallingTheProvider()
    {
        var handler = new StubHandler(HttpStatusCode.OK, "{}");

        var result = await CreateTurnstile(handler).VerifyAsync(new CaptchaVerificationRequest { Token = "t" }, TestContext.Current.CancellationToken);

        Assert.True(result.Unavailable);
        Assert.Null(handler.Body);
    }

    [Fact]
    public async Task AnEndlessToken_IsRefused_WithoutCallingTheProvider()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true}""");
        var request = Request();
        request.Token = new string('x', 10_001);

        var result = await CreateTurnstile(handler).VerifyAsync(request, TestContext.Current.CancellationToken);

        Assert.False(result.Success);
        Assert.False(result.Unavailable);
        Assert.Null(handler.Body);
    }

    [Fact]
    public async Task HCaptcha_SendsTheSiteKey()
    {
        var handler = new StubHandler(HttpStatusCode.OK, """{"success":true}""");
        var provider = new HCaptchaCaptchaProvider(Factory(handler), Options.Create(new CaptchaOptions()), NullLogger<HCaptchaCaptchaProvider>.Instance);

        await provider.VerifyAsync(Request(), TestContext.Current.CancellationToken);

        Assert.Contains("sitekey=site-1", handler.Body);
        Assert.Equal("https://api.hcaptcha.com/siteverify", handler.Url);
    }

    private static CaptchaVerificationRequest Request() => new() { Token = "token-1", SecretKey = "secret-1", SiteKey = "site-1", RemoteIp = "203.0.113.7" };

    private static TurnstileCaptchaProvider CreateTurnstile(StubHandler handler) =>
        new(Factory(handler), Options.Create(new CaptchaOptions()), NullLogger<TurnstileCaptchaProvider>.Instance);

    private static ReCaptchaV3CaptchaProvider CreateReCaptcha(StubHandler handler) =>
        new(Factory(handler), Options.Create(new CaptchaOptions()), NullLogger<ReCaptchaV3CaptchaProvider>.Instance);

    private static IHttpClientFactory Factory(StubHandler handler)
    {
        var factory = new Mock<IHttpClientFactory>();
        factory.Setup(x => x.CreateClient(It.IsAny<string>())).Returns(() => new HttpClient(handler, disposeHandler: false));
        return factory.Object;
    }

    private sealed class StubHandler : HttpMessageHandler
    {
        private readonly HttpStatusCode _status;
        private readonly string _json;
        private readonly Exception _exception;

        public StubHandler(HttpStatusCode status, string json) => (_status, _json) = (status, json);

        public StubHandler(Exception exception) => _exception = exception;

        public string Body { get; private set; }

        public string Url { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Url = request.RequestUri?.ToString();
            Body = request.Content == null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (_exception != null)
            {
                throw _exception;
            }

            return new HttpResponseMessage(_status) { Content = new StringContent(_json, Encoding.UTF8, "application/json") };
        }
    }
}
