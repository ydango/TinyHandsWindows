# Third-party notices

TinyHands for Windows is a Windows port of **TinyHand** for macOS
(https://github.com/nilbuild/tinyhand). The behaviour and the pointer geometry follow
the original, and `scripts/fetch-assets.ps1` downloads its hand pictures and tap sounds into
`assets/`, saving the pictures again as smaller files that look the same, and filling in the stitches of the plush hand. `docs/demo.gif` shows one of the hands. Those files are used under the license below.

```
MIT License

Copyright (c) 2026 Kamran Ahmed

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## Build tools

The Windows API declarations are generated at build time by
[Microsoft.Windows.CsWin32](https://github.com/microsoft/CsWin32) (MIT License) from the
[Win32 metadata](https://github.com/microsoft/win32metadata) (MIT License). The package itself is not shipped.

The setup program is built with [Inno Setup](https://jrsoftware.org/isinfo.php) (Inno Setup License, © Jordan Russell and
Martijn Laan) and contains its installer and uninstaller. The zip contains neither.
