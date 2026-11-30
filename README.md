<p align="center">
  <img src="development-logo.png" width=128 height=128>
  <h3 align="center">WpfGram</h3>

  <p align="center">
    An unofficial Telegram desktop client for Windows, built with WPF and TDLib.
  </p>
</p>

<p align="center">
  <a href="https://github.com/Mumtozbekov/WpfGram/actions/workflows/build.yml"><img src="https://github.com/Mumtozbekov/WpfGram/actions/workflows/build.yml/badge.svg" alt="Build"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-MIT-blue.svg" alt="MIT license"></a>
</p>

WpfGram is an early-stage, work-in-progress client. It uses [TDLib](https://github.com/tdlib/td) for the
Telegram protocol and [WPF UI](https://github.com/lepoco/wpfui) for a Fluent, dark-themed interface.

## Screenshots

![Chat list and conversation](/ScreenShots/Screen1.png)
![Conversation](/ScreenShots/ScreenShot2.png)

## Features

What works today:

**Sign-in**
- Phone number with a country picker
- Login code and two-step verification password

**Chat list**
- Chats in Telegram's own order, pinned chats with a pin icon
- Drafts shown as a red "Qoralama:" line
- Chat folder tabs (Barchasi, your Telegram folders in their order, Arxiv) with unread chat counts
- Unread badge (grey for muted chats)
- Avatars, last message preview and time
- Animated typing / action indicator
- Loads 30 chats at start and more as you scroll

**Search**
- Search box above the chat list (Ctrl+K / Ctrl+F, Esc to leave): your chats, public chats and
  messages, with more messages loaded as you scroll
- Clicking a found message opens the chat at that message and highlights it
- Search inside the open chat (🔍 in the chat header), ↑/↓ or Enter/Shift+Enter between matches
- Clicking a hashtag searches for it in the chat

**Messages**
- History with loading on scroll
- Formatted text: bold, italic, underline, strikethrough, inline code, code blocks with a Copy
  button, quotes, spoilers (click to reveal), links, e-mail and phone links, mentions (click to open
  the chat) and highlighted hashtags. Only http, https, tg, mailto and tel links are opened.
- Colour emoji everywhere, drawn by [EmojiRendering](https://github.com/Mumtozbekov/EmojiRendering)
- Photos: blurred preview, download, full-size media viewer, formatted captions
- Voice notes: play/pause, waveform with seeking, 1x / 1.5x / 2x, the next voice note plays
  automatically; one audio at a time. Recording: hold the mic button, slide left to cancel
- Videos: thumbnail, duration, playback in the media viewer (seek, volume, full screen)
- GIFs: muted, looping while on screen; video messages: round, play with sound on click
- Files and music: size, download progress, cancel, Open / Show in folder. Programs and scripts
  (`.exe`, `.bat`, `.ps1`, `.js`, `.msi`, `.lnk`, ...) ask for confirmation before opening
- Sending files: 📎, drag & drop or Ctrl+V (images and copied files); photos and videos as an album,
  or as files; caption; upload progress on the message
- Stickers: static (WebP) and animated (TGS/Lottie), premium sticker animation
- Animated emoji, including the click effect
- Reply preview with the replied-to sender
- Reactions (read-only)
- Read state of outgoing messages
- Service messages for members joining, leaving, being added or removed
- Sending text messages: Enter sends, Shift+Enter adds a line, optional Telegram MarkdownV2
  (`*bold*`, `_italic_`, `||spoiler||`, `` `code` ``, `[text](url)`; text that is not valid
  MarkdownV2 is sent as typed)
- Send state of outgoing messages: clock while sending, red "!" if it failed (with **Resend**)
- Message menu (right click): reply, edit, copy text, copy link (supergroups and channels),
  forward to another chat, delete for me or for everyone, as far as Telegram allows
- Reply and edit panel above the input, Esc cancels
- Drafts: saved when you leave a chat, restored when you come back, shown in the chat list
- Edited messages update in place and are marked "tahrirlangan"

**Local data**
- Everything is stored under `%LocalAppData%\WpfGram` (`tdlib\`, `files\`, `logs\`)
- The TDLib database is encrypted with a key protected by Windows DPAPI for the current user

## Requirements

- Windows 10 or later
- [.NET 8 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/8.0) **x86** to run it
- The app is built for **x86** (the bundled TDLib libraries are 32-bit)

To build it you also need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) and
[Git LFS](https://git-lfs.com/). The TDLib binaries are stored in LFS.

## Build

1. Clone with LFS (native libraries) and submodules (EmojiRendering):

   ```
   git lfs install
   git clone --recurse-submodules https://github.com/Mumtozbekov/WpfGram.git
   ```

   In an existing clone: `git submodule update --init`.

2. Get your own Telegram API credentials. Sign in at [my.telegram.org](https://my.telegram.org),
   open **API development tools** and create an application. Copy its `api_id` and `api_hash`.

3. Create `WpfGram/appsettings.local.json` next to `appsettings.json`. This file is git-ignored and is
   never included in published packages.

   ```json
   {
     "Telegram": {
       "ApiId": 1234567,
       "ApiHash": "0123456789abcdef0123456789abcdef"
     }
   }
   ```

4. Build, test and run:

   ```
   dotnet build WpfGram.sln
   dotnet test
   dotnet run --project WpfGram
   ```

Settings are read in this order, each overriding the previous one:

1. `appsettings.json` (committed, keys left empty)
2. `appsettings.local.json` (local, git-ignored)
3. Environment variables `WPFGRAM_Telegram__ApiId` and `WPFGRAM_Telegram__ApiHash`

If no credentials are found, the app shows an error and exits.

Third-party libraries and their licenses are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Roadmap

- Custom emoji
- Forwarding several messages at once, server-side chat search in the forward dialog
- Creating and editing chat folders
- Pitch-preserving voice playback speed, video duration/size detection when sending
- Notifications

## Contributing

Issues and pull requests are welcome.

- Branch from `develop` and open the pull request against `develop`.
- Make sure `dotnet build` and `dotnet test` pass; CI runs both on every push and pull request.
- Follow the style in `.editorconfig`.
- Never commit API keys: put them in `appsettings.local.json`.
- For larger changes, open an issue first so the approach can be discussed.

## License

[MIT](LICENSE) © 2024 Sarvar Mumtozbekov
