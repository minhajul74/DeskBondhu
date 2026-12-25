# RemoteSoft

A small, free remote desktop app for Windows 10 and 11. See and control a friend's PC, only after they accept.

- Every PC gets a permanent 9-digit address.
- Each request must be accepted on the other PC. There is no unattended access.
- A red bar stays on screen while a PC is shared. **Stop Sharing** ends the session at once.
- Screen, mouse and keyboard travel encrypted between the two PCs, not through the database.
- No ads, waiting time, file transfer, chat or recording.

## Using it

1. Both people start RemoteSoft and sign in.
2. The person who needs help reads out the address shown in the app.
3. The helper types it under **Control another PC** and presses **Connect**.
4. The other person presses **Accept**.
5. Either person can end the session with **Stop Sharing** or **Disconnect**.

RemoteSoft must be open on both PCs.

## Status

Early version. Screen sharing, mouse, keyboard and Stop were tested between two app panels on one Windows 11 PC, with a stand-in for the Supabase server. Sign-in, addresses and requests were also tried on a live Supabase project.

**Not yet tested:**

- two separate PCs, or any connection over the internet
- a full session, from Accept to Stop, through a live Supabase project
- several screens
- Windows 10

## Adding a friend

The person who runs the Supabase project creates the account:

1. In the Supabase dashboard, open **Authentication**, then **Users**, and choose **Add user**.
2. Enter the friend's email and a password, and keep **Auto Confirm** on.
3. Send the friend the release zip, and give them the password privately.

**Create account** in the app works only for people who can receive the confirmation email. See [Free hosting limits](#free-hosting-limits).

## Setup for developers

You need Windows, the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0), a free [Supabase](https://supabase.com) project, and the [WebView2 Runtime](https://developer.microsoft.com/microsoft-edge/webview2/) (already part of Windows 11).

1. In the Supabase SQL Editor, run each file in `supabase/migrations` once, in order of file name.
2. Copy `src/RemoteSoft.App/appsettings.example.json` to `appsettings.Local.json` in the same folder. Fill in the Project URL and the **publishable** key. Git ignores this file. Never use a secret or service-role key; the app refuses them.
3. Run:

```powershell
dotnet test
dotnet run --project src/RemoteSoft.App
```

To test with two accounts on one PC, start a second debug copy with its own sign-in and address:

```powershell
$env:REMOTESOFT_PROFILE = 'second'; dotnet run --project src/RemoteSoft.App
```

`supabase/tests` holds the database checks. Run them only on a throwaway local PostgreSQL, never on the live project.

## Making a release

1. Raise `Version` in `src/RemoteSoft.App/RemoteSoft.App.csproj` and run `dotnet test`.
2. Build one `RemoteSoft.exe` that runs without installing .NET:

```powershell
dotnet publish src/RemoteSoft.App -c Release -r win-x64 -p:DebugType=none -o publish/release
```

3. Zip it:

```powershell
Compress-Archive publish/release/RemoteSoft.exe publish/RemoteSoft-win-x64.zip -Force
```

4. On GitHub, open **Releases**, choose **Draft a new release**, create a tag such as `v0.1.0`, attach the zip and publish.

The exe contains your `appsettings.Local.json`, so everyone who has it can see the Project URL and publishable key. These are made to be public; the database rules protect the data.

Friends need 64-bit Windows 10 or 11. They unzip the file and start `RemoteSoft.exe`; nothing is installed. The app is not code-signed, which has two effects:

- SmartScreen may show "Windows protected your PC". **More info**, then **Run anyway** starts the app.
- On Windows 11 PCs with [Smart App Control](https://support.microsoft.com/windows/smart-app-control-faq-285ea03d-fa88-4d56-882e-6698afdb7003) turned on, Windows can block the app with no way to allow just this one. The lasting fix is to sign the app.

If RemoteSoft closes because of an unexpected error, it shows a message and writes `%LOCALAPPDATA%\RemoteSoft\error.log`.

## Connection limits

RemoteSoft uses STUN to find a direct route between the PCs. Some networks block this, for example many mobile networks, office firewalls, and providers that share one public address among customers. The session then ends with "could not connect in time".

The fix is a TURN server, which relays the encrypted traffic. **RemoteSoft does not include one yet.** [Cloudflare TURN](https://developers.cloudflare.com/realtime/turn/faq/) lists 1,000 GB a month free, then $0.05 per GB. Its secret key must stay on a server, such as a Supabase Edge Function that gives signed-in users [short-lived credentials](https://developers.cloudflare.com/realtime/turn/generate-credentials/). It must never be put in the app or this repository.

Windows also blocks remote input while an administrator window or a permission (UAC) prompt is in front. The person at that PC has to handle those.

## Free hosting limits

Checked in December 2026. See [Supabase pricing](https://supabase.com/pricing) for current numbers.

- A free project is paused after about a week without use. Nobody can sign in until you resume it in the dashboard.
- [200 live connections](https://supabase.com/docs/guides/realtime/limits) at once. Each open app uses one.
- [Built-in email](https://supabase.com/docs/guides/auth/auth-smtp) sends 2 messages an hour, only to members of your Supabase team. If email confirmation is on, friends cannot use **Create account** until you set up custom SMTP. [Adding a friend](#adding-a-friend) works without it.

## More

[docs/architecture.md](docs/architecture.md) explains the design and the security rules.
