# Sauti Pro for .NET (C#)

Send SMS, WhatsApp and one-time codes from .NET 6 or newer. No dependencies.

```bash
dotnet add package SautiPro
```

Get an API key from **Developers > API keys** in your Sauti Pro portal.

```csharp
using SautiPro;

var sp = new SautiProClient(Environment.GetEnvironmentVariable("SAUTIPRO_API_KEY")!);

await sp.SmsAsync("254712345678", "Your order has shipped", new { sender_id = "ACMEFOODS" });
await sp.WhatsAppAsync("SP_WP_7K2M", "254712345678", "Hello from Acme Foods");
await sp.NotifyAsync("254712345678", "Your appointment is at 10am"); // WhatsApp, else SMS
```

Results are `JsonElement`s, exactly as the API returns them.

## One-time codes

```csharp
var otp = await sp.SendOtpAsync("254712345678", new { channel = "auto" });
var otpId = otp.GetProperty("otp_id").GetString()!;
// later, when the user types the code
if (await sp.CheckOtpAsync(otpId, code)) { /* verified */ }
```

## Send later, or price it first

```csharp
await sp.SmsAsync("254712345678", "Happy holidays!", new { send_at = "2026-12-24T09:00:00+03:00" });
await sp.SmsAsync("254712345678", "Test", new { dry_run = true }); // price and checks, nothing sent
await sp.ScheduledAsync();
await sp.CancelScheduledAsync("SCH01J...");
```

## Errors

```csharp
try { await sp.SmsAsync(to, text); }
catch (SautiProException e) { Console.WriteLine($"{e.Code} {e.HttpStatus} {e.RetryAfter}"); }
```

## Everything else

Any endpoint in the API reference works through `GetAsync` and `PostAsync`. If your provider gave you their own address: `new SautiProClient(key, "https://their-domain")`.

Full reference: https://www.sautipro.co.ke/developers
