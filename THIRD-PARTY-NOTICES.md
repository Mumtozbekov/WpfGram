# Third-party notices

WpfGram uses the following libraries. This file is copied next to the app in builds and release
packages.

| Package | Version | License |
|---|---|---|
| [NAudio.Core](https://github.com/naudio/NAudio) | 2.2.1 | MIT |
| [NAudio.WinMM](https://github.com/naudio/NAudio) | 2.2.1 | MIT |
| [Concentus](https://github.com/lostromb/concentus) (managed Opus codec) | 2.2.3 | BSD-style Opus license, below |
| [Concentus.OggFile](https://github.com/lostromb/concentus.oggfile) | 1.0.7 | MIT |
| Microsoft.Win32.Registry, System.Security.AccessControl, System.Security.Principal.Windows (via NAudio.WinMM) | 4.7.0 | MIT |
| System.Memory 4.5.4, System.Numerics.Vectors 4.5.0 (via Concentus) | | MIT |
| [H.NotifyIcon.Wpf](https://github.com/HavenDV/H.NotifyIcon), H.NotifyIcon, H.GeneratedIcons.System.Drawing (tray icon) | 2.3.2 | MIT |
| [CommunityToolkit.WinUI.Notifications](https://github.com/CommunityToolkit/WindowsCommunityToolkit) (Windows toasts) | 7.1.2 | MIT |
| System.Drawing.Common (via H.NotifyIcon) | 9.0.1 | MIT |
| System.Reflection.Emit 4.7.0, System.ValueTuple 4.5.0 (via CommunityToolkit.WinUI.Notifications) | | MIT |
| WinRT.Runtime (C#/WinRT, part of the .NET SDK's Windows targeting) | | MIT |
| Microsoft.Windows.SDK.NET (Windows SDK projection for the `net8.0-windows10.0.19041.0` target) | 10.0.19041.57 | [Windows SDK license](https://aka.ms/WinSDKLicenseURL) |
| [SkiaSharp.HarfBuzz](https://github.com/mono/SkiaSharp), [HarfBuzzSharp](https://github.com/mono/SkiaSharp) (emoji shaping, via EmojiRendering) | 2.88.9 / 7.3.0.3 | MIT; the bundled native [HarfBuzz](https://github.com/harfbuzz/harfbuzz) is under the "Old MIT" license |
| Emoji data in `Assets/Emoji/emoji.json`, generated from [Unicode emoji-test.txt](https://unicode.org/Public/emoji/15.1/emoji-test.txt) 15.1 | | [Unicode License v3](https://www.unicode.org/license.txt) |

## NAudio

MIT License. Copyright (c) 2020 Mark Heath.

## Concentus

```
Copyright (c) by various holding parties, including (but not limited to):
Skype Limited, Xiph.Org Foundation, CSIRO, Microsoft Corporation,
Jean-Marc Valin, Gregory Maxwell, Mark Borgerding, Timothy B. Terriberry,
Logan Stromberg. All rights are reserved by their respective holders.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are met:

* Redistributions of source code must retain the above copyright notice, this
  list of conditions and the following disclaimer.

* Redistributions in binary form must reproduce the above copyright notice,
  this list of conditions and the following disclaimer in the documentation
  and/or other materials provided with the distribution.

* Neither the name of Internet Society, IETF or IETF Trust, nor the
   names of specific contributors, may be used to endorse or promote
   products derived from this software without specific prior written
   permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE ARE
DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT HOLDER OR CONTRIBUTORS BE LIABLE
FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR
SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER
CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY,
OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

WpfGram uses only the managed (C#) Concentus codec; no native Opus library is shipped.
