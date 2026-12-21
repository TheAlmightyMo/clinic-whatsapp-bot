# Security notes

## 2026-12-21 — App Secret exposed in chat

During Session 2 setup, the Meta **App Secret** for the "ClinicBot Demo" app was
pasted into the assistant chat transcript. Per CONSTITUTION Art. 2, a leaked
secret must be rotated immediately.

**Action required (before recording the demo):**
1. In the Meta App dashboard → App settings → Basic → **Reset** the App Secret.
2. Set the new value where the API runs:
   `dotnet user-secrets set "WhatsApp:AppSecret" "<new secret>" --project src/ClinicBot.Api`

The exposed value is **not** recorded in this file. No other secret is known to be
exposed. The Verify Token is a self-chosen webhook handshake string, not sensitive.
