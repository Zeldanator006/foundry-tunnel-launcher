# Foundry Tunnel Launcher

A tiny Windows app for hosting [Foundry Virtual Tabletop](https://foundryvtt.com) for your players
**without port forwarding**. Press **Start**: it launches Foundry, opens a free
[Cloudflare Quick Tunnel](https://developers.cloudflare.com/cloudflare-one/connections/connect-networks/do-more-with-tunnels/trycloudflare/),
and gives you a `https://….trycloudflare.com` link to send your players (it's copied to your clipboard).

It's meant as a simple replacement for Porthole-style "one click and share the link" hosting.

- No Cloudflare account, domain, router setup or firewall changes needed.
- HTTPS out of the box (Cloudflare handles the certificate).
- Press **Stop** (or close the window) and the link stops working. If the app started Foundry, it closes Foundry too.

> Not affiliated with Foundry Gaming LLC or Cloudflare.

## Download

Grab `FoundryTunnelLauncher.exe` from the [Releases](../../releases) page. It's a single
self-contained file, so you don't need to install anything. Windows SmartScreen may warn because the
file isn't code-signed: click **More info → Run anyway**.

## Use it

1. Install Foundry VTT normally and make sure it works on your own PC first.
2. Run `FoundryTunnelLauncher.exe`. It finds Foundry in the default install location. If it can't,
   click **Browse…** and pick `Foundry Virtual Tabletop.exe`.
3. Pick a world from the **World** list (your worlds are read from Foundry's data folder), or:
   - **Normal start-up** opens Foundry's usual Setup screen, where you choose the world yourself.
   - **New world...** starts Foundry on its Setup screen so you can create a world there
     (Game Worlds → Create World), then launch it.
4. Click **Start** (or double-click a world). The first time, it downloads `cloudflared.exe` (about 60 MB) from Cloudflare's
   official GitHub releases into `%LOCALAPPDATA%\FoundryTunnelLauncher\`.
5. When it says **You're live!**, the link is already on your clipboard. Paste it to your players.
   A brand-new link can take up to ~30 seconds before it loads for everyone.

### Important: set passwords

Anyone with the link can reach your Foundry server. Before you share it:

- In Foundry's **Setup → Configuration**, set an **Administrator Password**.
- Give each player's user account in your world a password.

### Notes

- **The link changes every time you press Start.** That's how free Quick Tunnels work. Just send the new
  link before each session. (For a permanent address you'd need a Cloudflare account and your own
  domain with a *named* tunnel, which is outside the scope of this app.)
- **Port:** Foundry uses port `30000` by default. If you changed it in Foundry's Configuration, the
  app reads it from Foundry's `options.json` automatically.
- **Already running Foundry?** If something is already listening on the port, the app skips
  launching Foundry and just opens the tunnel. It can't switch worlds in a Foundry that's already
  open, so launch the world from Foundry's window in that case.
- **How picking a world works:** the app starts Foundry with its `--world=<id>` option. Foundry may
  remember that as its default world, so when Foundry closes the app puts your previous default back.
- **Headless / Node server:** instead of the `.exe`, you can pick `resources\app\main.js` (or `main.mjs`)
  to run Foundry with Node.js (needs `node` on your PATH). In this mode the *Port* and *Data folder*
  fields are passed to Foundry directly.
- Quick Tunnels are a free Cloudflare service intended for testing and small use; Cloudflare doesn't
  guarantee uptime for them. They've worked well for small groups, but if the tunnel drops, press Start
  again to get a new link.

## Build from source

Needs the .NET 8 SDK.

```powershell
dotnet publish src -c Release -o publish
# -> publish\FoundryTunnelLauncher.exe
```

GitHub Actions builds the exe for each push. Pushing a tag like `v1.0.0` publishes a release with the exe attached.

## License

MIT
