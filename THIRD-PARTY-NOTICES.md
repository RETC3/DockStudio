# Componenti di terze parti

Le app DockStudio (ScreenLove, DockSpace, DockPDF, DockPost e il launcher DockStudio) sono distribuite con la licenza
GPL-3.0-or-later (vedi [LICENSE](LICENSE)). Includono questi componenti open source, ognuno con la propria licenza,
compatibile con la GPL-3.0:

| Componente | Licenza | Progetto |
|---|---|---|
| .NET runtime (eseguibili autonomi) | MIT | https://github.com/dotnet/runtime |
| Avalonia, Avalonia.Desktop, Avalonia.Themes.Fluent | MIT | https://github.com/AvaloniaUI/Avalonia |
| SkiaSharp (con la libreria nativa Skia) | MIT (Skia: BSD-3-Clause) | https://github.com/mono/SkiaSharp |
| PDFsharp | MIT | https://github.com/empira/PDFsharp |
| PDFium (pacchetto bblanchon.PDFium.Win32) | Apache-2.0 / BSD-3-Clause | https://github.com/bblanchon/pdfium-binaries |
| DocumentFormat.OpenXml (Open XML SDK) | MIT | https://github.com/dotnet/Open-XML-SDK |
| NAudio | MIT | https://github.com/naudio/NAudio |
| ZXing.Net | Apache-2.0 | https://github.com/micjahn/ZXing.Net |
| System.Security.Cryptography.Pkcs | MIT | https://github.com/dotnet/runtime |
| Whisper.net (con le librerie native whisper.cpp e ggml) | MIT | https://github.com/sandrohanea/whisper.net |
| Microsoft.Extensions.AI.Abstractions | MIT | https://github.com/dotnet/extensions |
| MailKit, MimeKit | MIT | https://github.com/jstedfast/MailKit |
| Microsoft.Data.Sqlite (con SQLite, di pubblico dominio) | MIT | https://github.com/dotnet/efcore |
| AngleSharp | MIT | https://github.com/AngleSharp/AngleSharp |
| Microsoft.Identity.Client (MSAL) | MIT | https://github.com/AzureAD/microsoft-authentication-library-for-dotnet |
| PstBuilder (scrittura dei file PST) | MIT | https://github.com/ml-ls/PST-Builder |
| Ical.Net (calendari e inviti di DockPost) | MIT | https://github.com/ical-org/ical.net |
| NodaTime (fusi orari, usata da Ical.Net) | Apache-2.0 | https://github.com/nodatime/nodatime |
| ParoIT.PSTFileFormat, pstfileformat-ng (lettura dei file PST) | LGPL-3.0-or-later | https://github.com/paro-it-de/pstfileformat-ng |

ScreenLove scarica i modelli di riconoscimento del parlato solo quando l'utente trascrive un video:
sono i modelli Whisper di OpenAI (licenza MIT) nel formato di whisper.cpp,
da https://huggingface.co/ggerganov/whisper.cpp.

Gli installer sono creati con [Inno Setup](https://jrsoftware.org/isinfo.php) (licenza di Inno Setup).

I siti (cartelle `site/` e `web/`) usano questi caratteri, con licenza SIL Open Font License 1.1:
Inter, Archivo, Geist Mono, DM Sans, Fraunces.

The DockStudio apps are licensed under GPL-3.0-or-later and bundle the open source components listed above,
each under its own GPL-3.0-compatible license.
