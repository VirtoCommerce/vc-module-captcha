using System.Collections.Generic;
using VirtoCommerce.Platform.Core.Settings;

namespace VirtoCommerce.Captcha.Core;

public static class ModuleConstants
{
    public const string ModuleId = "VirtoCommerce.Captcha";

    public static class Security
    {
        public static class Permissions
        {
            /// <summary>
            /// An authenticated caller with this permission (a BFF, an integration) runs protected operations without a token. Anonymous callers never skip the check.
            /// </summary>
            public const string Bypass = "captcha:bypass";

            /// <summary>
            /// An authenticated caller with this permission (a BFF) may pass the buyer's address in the X-Buyer-IP header; it is ignored from anyone else.
            /// </summary>
            public const string ForwardBuyerIp = "captcha:buyer-ip:forward";

            public static string[] AllPermissions { get; } = [Bypass, ForwardBuyerIp];
        }
    }

    public static class Modes
    {
        public const string Inherit = "Inherit";
        public const string Off = "Off";
        public const string Report = "Report";
        public const string Adaptive = "Adaptive";
        public const string Always = "Always";
    }

    public static class Providers
    {
        public const string Turnstile = "Turnstile";
        public const string ReCaptchaV3 = "ReCaptchaV3";
        public const string HCaptcha = "HCaptcha";
        public const string Altcha = "Altcha";
        public const string Simulator = "Simulator";

        public static string[] All { get; } = [Turnstile, ReCaptchaV3, HCaptcha, Altcha, Simulator];
    }

    public const string StoreSettingsType = "Store";

    public const string BuyerIpHeaderName = "X-Buyer-IP";

    public static class Settings
    {
        public static class General
        {
            private const decimal DefaultMinScore = 0.5m;

            public static SettingDescriptor Mode { get; } = new()
            {
                Name = "Captcha.Mode",
                GroupName = "Captcha|General",
                ValueType = SettingValueType.ShortText,
                AllowedValues = [Modes.Off, Modes.Report, Modes.Adaptive, Modes.Always],
                DefaultValue = Modes.Off,
            };

            public static SettingDescriptor Provider { get; } = new()
            {
                Name = "Captcha.Provider",
                GroupName = "Captcha|General",
                ValueType = SettingValueType.ShortText,
                AllowedValues = [.. Providers.All],
                DefaultValue = Providers.Turnstile,
            };

            public static SettingDescriptor SiteKey { get; } = new()
            {
                Name = "Captcha.SiteKey",
                GroupName = "Captcha|General",
                ValueType = SettingValueType.ShortText,
                DefaultValue = string.Empty,
            };

            public static SettingDescriptor MinScore { get; } = new()
            {
                Name = "Captcha.MinScore",
                GroupName = "Captcha|General",
                ValueType = SettingValueType.Decimal,
                DefaultValue = DefaultMinScore,
            };

            public static SettingDescriptor ProtectedOperations { get; } = new()
            {
                Name = "Captcha.ProtectedOperations",
                GroupName = "Captcha|General",
                ValueType = SettingValueType.LongText,
                DefaultValue = string.Join(", ", DefaultProtectedOperations),
            };

            public static IEnumerable<SettingDescriptor> AllGeneralSettings
            {
                get
                {
                    yield return Mode;
                    yield return Provider;
                    yield return SiteKey;
                    yield return MinScore;
                    yield return ProtectedOperations;
                }
            }
        }

        public static class Adaptive
        {
            private const int DefaultWindowMinutes = 15;
            private const int DefaultFailedSignInsPerAccount = 3;
            private const int DefaultFailedSignInsPerIp = 10;
            private const int DefaultFailedSignInsTotal = 100;
            private const int DefaultFailedSignInsTotalPerIp = 5;
            private const int DefaultRequestsPerIp = 10;
            private const int DefaultMessagesPerAddress = 3;
            private const int DefaultRequestsPerOperationPerHour = 300;

            public static SettingDescriptor WindowMinutes { get; } = new()
            {
                Name = "Captcha.Adaptive.WindowMinutes",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultWindowMinutes,
            };

            public static SettingDescriptor FailedSignInsPerAccount { get; } = new()
            {
                Name = "Captcha.Adaptive.FailedSignInsPerAccount",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultFailedSignInsPerAccount,
            };

            public static SettingDescriptor FailedSignInsPerIp { get; } = new()
            {
                Name = "Captcha.Adaptive.FailedSignInsPerIp",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultFailedSignInsPerIp,
            };

            public static SettingDescriptor FailedSignInsTotal { get; } = new()
            {
                Name = "Captcha.Adaptive.FailedSignInsTotal",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultFailedSignInsTotal,
            };

            public static SettingDescriptor FailedSignInsTotalPerIp { get; } = new()
            {
                Name = "Captcha.Adaptive.FailedSignInsTotalPerIp",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultFailedSignInsTotalPerIp,
            };

            public static SettingDescriptor RequestsPerIp { get; } = new()
            {
                Name = "Captcha.Adaptive.RequestsPerIp",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultRequestsPerIp,
            };

            public static SettingDescriptor MessagesPerAddress { get; } = new()
            {
                Name = "Captcha.Adaptive.MessagesPerAddress",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultMessagesPerAddress,
            };

            public static SettingDescriptor RequestsPerOperationPerHour { get; } = new()
            {
                Name = "Captcha.Adaptive.RequestsPerOperationPerHour",
                GroupName = "Captcha|Adaptive",
                ValueType = SettingValueType.PositiveInteger,
                DefaultValue = DefaultRequestsPerOperationPerHour,
            };

            public static IEnumerable<SettingDescriptor> AllAdaptiveSettings
            {
                get
                {
                    yield return WindowMinutes;
                    yield return FailedSignInsPerAccount;
                    yield return FailedSignInsPerIp;
                    yield return FailedSignInsTotal;
                    yield return FailedSignInsTotalPerIp;
                    yield return RequestsPerIp;
                    yield return MessagesPerAddress;
                    yield return RequestsPerOperationPerHour;
                }
            }
        }

        /// <summary>
        /// Settings a store can override. "Inherit" and an empty value take the global setting.
        /// </summary>
        public static class Store
        {
            public static SettingDescriptor Mode { get; } = new()
            {
                Name = "Captcha.Store.Mode",
                GroupName = "Captcha",
                ValueType = SettingValueType.ShortText,
                // A store can only tighten the platform mode, so Off and Report are not offered
                AllowedValues = [Modes.Inherit, Modes.Adaptive, Modes.Always],
                DefaultValue = Modes.Inherit,
            };

            public static SettingDescriptor Provider { get; } = new()
            {
                Name = "Captcha.Store.Provider",
                GroupName = "Captcha",
                ValueType = SettingValueType.ShortText,
                AllowedValues = [Modes.Inherit, .. Providers.All],
                DefaultValue = Modes.Inherit,
            };

            public static SettingDescriptor SiteKey { get; } = new()
            {
                Name = "Captcha.Store.SiteKey",
                GroupName = "Captcha",
                ValueType = SettingValueType.ShortText,
                DefaultValue = string.Empty,
            };

            public static IEnumerable<SettingDescriptor> AllStoreSettings
            {
                get
                {
                    yield return Mode;
                    yield return Provider;
                    yield return SiteKey;
                }
            }
        }

        public static IEnumerable<SettingDescriptor> AllSettings
        {
            get
            {
                foreach (var setting in General.AllGeneralSettings)
                {
                    yield return setting;
                }

                foreach (var setting in Adaptive.AllAdaptiveSettings)
                {
                    yield return setting;
                }

                foreach (var setting in Store.AllStoreSettings)
                {
                    yield return setting;
                }
            }
        }
    }

    /// <summary>
    /// Operations protected out of the box: interactive sign-ins and the anonymous operations that create accounts or send e-mails.
    /// The second sign-in step ("sign-in:mfa") is not here: it needs a token issued after a correct password and has its own attempt limits.
    /// </summary>
    public static IReadOnlyList<string> DefaultProtectedOperations { get; } =
    [
        "sign-in:password",
        "sign-in:otp_email",
        "sign-in:back-office",
        "request-otp-code",
        "request-password-reset",
        "requestRegistration",
        "sendPasswordResetEmail",
        "sendVerifyEmail",
    ];
}
