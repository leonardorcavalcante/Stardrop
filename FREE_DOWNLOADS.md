# Free Nexus downloads

Build the checkout with `nix build`, launch it with `nix run`, or open the .NET development environment with `nix develop`. Linux uses the desktop Secret Service for the personal Nexus API key. The flake includes the keyring client. When the desktop has no unlocked keyring, a new login lasts for the current session.

On Linux, install the desktop entry and associate the Nexus protocol once:

```sh
nix build --out-link ~/.local/share/stardrop-native
install -Dm644 ~/.local/share/stardrop-native/share/applications/stardrop.desktop ~/.local/share/applications/stardrop.desktop
xdg-mime default stardrop.desktop x-scheme-handler/nxm
```

## Updating mods

Connect a personal API key in the Nexus menu. Stardrop validates the key against the Nexus v1 user endpoint and reads the account tier. Check for updates, then use the install link on an individual row, **Install All Updates**, or **Install Updates for Enabled Mods**. Collection entries retain the versions pinned by their collection.

Stardrop matches SMAPI's suggested version to a Nexus file using the mod's Nexus update key and file flag. The queue processes one file at a time. For a free account, the system browser opens the official file page. Approve the mod manager download there and allow the browser to open Stardrop. Nexus controls login, waiting periods, and any extra prompts on that page. A personal API key alone authorizes metadata requests. The website issues the per-file authorization. [Nexus API download documentation](https://github.com/Nexus-Mods/node-nexus-api/blob/master/docs/classes/_nexus_.nexus.md)

The NXM callback identifies the game, mod, file and expiration. Stardrop obtains a signed URL from the API, streams the archive to disk using a separate HTTP client, validates it and installs it. The next queued file then opens for authorization. Keep the queue window open to see transfer speed, progress, and status. Pause stops the current transfer. Resume or retry requests fresh authorization and restarts the file. After restarting Stardrop, open **Download queue** and resume an interrupted item. Authorization keys and signed CDN addresses are excluded from the persistent queue.

For automatic updates, backups of replaced directories are retained below Stardrop's data directory in `Cache/Mod Backups`. A failed extraction restores the captured directories. Existing `config.json` files and profile selections are preserved. If an archive adds an unfamiliar mod to a bundle, the queue requests manual review. SMAPI compatibility notices and missing dependencies remain visible in the main mod list.

## Verification

Run `nix develop -c dotnet run --project tests/Checks.csproj` to exercise HTTP streaming and retries with isolated API and CDN transports, authorization failures, archive checks and backup recovery. Tests use temporary directories and synthetic credentials.
