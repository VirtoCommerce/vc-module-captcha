# Captcha

## Overview

Protects the anonymous operations that robots abuse: sign-in, registration, password reset and e-mail verification. It works for the storefront, the back office and direct API calls, because the check runs on the server.

By default the module asks nobody (`Off`). In the recommended `Adaptive` mode people sign in as before and see a check only when the activity looks automated.

The module implements the captcha contracts of the platform. Without the module the platform lets every request through as before.

## Providers

| Provider | What it needs | Notes |
|---|---|---|
| Cloudflare Turnstile | site key, secret | default |
| Google reCAPTCHA v3 | site key, secret | scores the visitor; the lowest accepted score is a setting |
| hCaptcha | site key, secret | |
| ALTCHA | a key you make up | self-hosted: the browser solves a small task, no request leaves for a third party |
| Simulator | `Captcha:Simulator:Enabled` | accepts made-up tokens, for local runs and tests only |

## Set up

1. Put the secret in the application settings (environment variables, a key vault). Secrets are never stored in the database and no API returns them.

   ```json
   {
     "Captcha": {
       "Turnstile": { "SecretKey": "..." }
     }
   }
   ```

2. Restart the platform.
3. In **Settings → Captcha** choose the provider, enter the site key and set the mode to `Report`. Look at the log for a few days and adjust the thresholds.
4. Switch the mode to `Adaptive`.

A mode other than `Off` is saved only when the provider is ready, so a half-finished setup cannot lock people out. The refusal names what is missing. `Off` can always be saved. The same check runs when a store is saved: a refused provider leaves the whole store unchanged. If the mode is forced through configuration, the platform writes an error to the log at startup instead.

`Captcha:Enabled = false` in the application settings turns captcha off everywhere, whatever the settings say.

### ALTCHA

```powershell
openssl rand -hex 32
```

Put the result into `Captcha:Altcha:SecretKey` (at least 32 characters, the same on every instance). No site key is needed.

| Application setting | Default | Meaning |
|---|---|---|
| `Captcha:Altcha:Cost` | 5000 | PBKDF2 iterations of one attempt |
| `Captcha:Altcha:MaxAttempts` | 1000 | the most attempts a task needs, the least is half of it |
| `Captcha:Altcha:LifetimeSeconds` | 600 | how long a task can be solved and used |

- The browser asks for the task on the address of the page. If the storefront has its own host or a proxy in front of it, pass `/api/captcha` from there to the platform, next to `/graphql` and `/connect/token`. Without it the host answers with its own page and the check cannot load, so shoppers who are asked for it cannot sign in. To test, open `https://<storefront>/api/captcha/altcha/challenge?operation=sign_in_password`: it must answer with JSON.
- The page must be open over HTTPS (or on localhost): browsers give no WebCrypto to plain HTTP pages.
- A strict Content Security Policy must allow workers of your own origin: `worker-src 'self'`.
- A task makes each attempt cost computer time. It does not tell a person from a robot, so it slows mass attacks down and does not stop a patient attacker. Raise `MaxAttempts` for a stronger brake and measure the wait on a phone.

## Modes

| Mode | Behavior |
|---|---|
| `Off` | no captcha |
| `Report` | counts and logs when a check would be asked, blocks nothing |
| `Adaptive` | asks only when one of the signals below is reached |
| `Always` | asks on every protected operation |

### Signals of the adaptive mode

Any one is enough. The counts are kept for `Captcha.Adaptive.WindowMinutes` (15).

| Setting `Captcha.Adaptive.*` | Default | Counts |
|---|---|---|
| `FailedSignInsPerAccount` | 3 | failed sign-ins to one account, by its login or its e-mail, from any address |
| `FailedSignInsPerIp` | 10 | failed sign-ins from one address |
| `FailedSignInsTotal` | 100 | failed sign-ins across all accounts: one password tried on many accounts from many addresses |
| `FailedSignInsTotalPerIp` | 5 | how much one address can add to that total, so a single source cannot turn the check on for everyone |
| `RequestsPerIp` | 10 | protected requests from one address |
| `MessagesPerAddress` | 3 | e-mails to one address |
| `RequestsPerOperationPerHour` | 300 | one operation, per hour |

A token rejected shortly before from the same address is a signal too.

Several platform instances share the counts only through Redis. Without it each instance counts on its own.

If the platform runs behind a proxy, set `ForwardedHeaders:KnownProxies` or `KnownIPNetworks`. Otherwise a client can make up its address and avoid the limits per address.

## Stores

A store can choose a stricter mode, another provider and its own site key in the store settings. It cannot loosen the platform's mode. A store with its own provider account has its own secret:

```json
{
  "Captcha": {
    "Stores": {
      "B2B-store": { "HCaptcha": { "SecretKey": "..." } }
    }
  }
}
```

## For developers

A client sends the token in the `X-Captcha-Token` header (or the `captcha_token` form field). A refusal has one of the codes `CAPTCHA_REQUIRED`, `CAPTCHA_INVALID` or `CAPTCHA_UNAVAILABLE` and names the `provider`, `siteKey` and `action` for the widget. The client shows the widget and repeats the request. A token works once.

For ALTCHA the widget gets its task from `GET /api/captcha/altcha/challenge?operation={action}&siteKey={siteKey}`, both values taken from the refusal. A solved task is accepted for that operation only.

To protect an operation of your own, put `[CaptchaProtected("my-operation")]` on the endpoint and add the name to the `Captcha.ProtectedOperations` setting.

| Permission | Allows an authenticated caller to |
|---|---|
| `captcha:bypass` | run protected operations without a token |
| `captcha:buyer-ip:forward` | pass the buyer's address in the `X-Buyer-IP` header |

## License

Copyright (c) Virto Solutions LTD.  All rights reserved.

Licensed under the Virto Commerce Open Software License (the "License"); you
may not use this file except in compliance with the License. You may
obtain a copy of the License at

<https://virtocommerce.com/open-source-license>

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or
implied.
