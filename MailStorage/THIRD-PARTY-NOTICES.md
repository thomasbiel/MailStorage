# Third-party notices

The following Microsoft NuGet packages are distributed unmodified under the MIT license.

| Package | Version | Reference |
| --- | --- | --- |
| [Microsoft.Extensions.Hosting.WindowsServices](https://www.nuget.org/packages/Microsoft.Extensions.Hosting.WindowsServices/10.0.16) | 10.0.16 | Direct |
| [System.ServiceProcess.ServiceController](https://www.nuget.org/packages/System.ServiceProcess.ServiceController/10.0.16) | 10.0.16 | Transitive |

© Microsoft Corporation. All rights reserved.

Both packages identify the same [upstream source revision](https://github.com/dotnet/dotnet/tree/70751fcf866e05a69b085a8d9e233b5da81aef80/src/runtime).
They share the same [MIT license](Licenses/dotnet-runtime-LICENSE.txt) and [upstream notices](Licenses/dotnet-runtime-THIRD-PARTY-NOTICES.txt).

The Windows file icon provider also uses these Microsoft packages, distributed unmodified from the same
[upstream .NET source revision](https://github.com/dotnet/dotnet/tree/8e0f8ed2312954727f8919d7d1c2f78b483b4ee7).

| Package | Version | Reference | License and notices |
| --- | --- | --- | --- |
| System.Drawing.Common | 10.0.15 | Direct | [MIT](Licenses/System.Drawing.Common-LICENSE.txt), [upstream notices](Licenses/System.Drawing.Common-THIRD-PARTY-NOTICES.txt) |
| Microsoft.Win32.SystemEvents | 10.0.15 | Transitive | [MIT](Licenses/dotnet-runtime-LICENSE.txt), [upstream notices](Licenses/Microsoft.Win32.SystemEvents-THIRD-PARTY-NOTICES.txt) |

© Microsoft Corporation. All rights reserved.

## MailKit and MimeKit.Core

Both NuGet packages are authored by Jeffrey Stedfast and distributed unmodified under the MIT license.
The license files contain the upstream copyright notices.

| Package | Version | Upstream source | License |
| --- | --- | --- | --- |
| [MailKit](https://www.nuget.org/packages/MailKit/5.1.1) | 5.1.1 | [MailKit repository](https://github.com/jstedfast/MailKit) | [MIT](Licenses/MailKit-LICENSE.txt) |
| [MimeKit.Core](https://www.nuget.org/packages/MimeKit.Core/5.1.1) | 5.1.1 | [MimeKit repository](https://github.com/jstedfast/MimeKit) | [MIT](Licenses/MimeKit.Core-LICENSE.txt) |

## SQLite dependencies

| Packages | Version | Upstream source | License |
| --- | --- | --- | --- |
| Microsoft.Data.Sqlite and Microsoft.Data.Sqlite.Core | 10.0.13 | [.NET source revision](https://github.com/dotnet/dotnet/tree/4099f83977f4d29604a9aeb971fb0a7bc1d5f699) | [MIT](Licenses/dotnet-runtime-LICENSE.txt) |
| SQLitePCLRaw.bundle_e_sqlite3, SQLitePCLRaw.core, SQLitePCLRaw.lib.e_sqlite3 and SQLitePCLRaw.provider.e_sqlite3 | 2.1.13 | [SQLitePCL.raw](https://github.com/ericsink/SQLitePCL.raw) | [Apache 2.0](Licenses/Apache-2.0.txt) |

The packages are distributed unmodified. Microsoft package copyright is © Microsoft Corporation. All rights reserved.
SQLitePCLRaw package copyright is Copyright 2014-2024 SourceGear, LLC. The bundled SQLite engine is [public domain](https://www.sqlite.org/copyright.html).

## Web frontend

The browser bundle uses [Lit 3.3.3](https://github.com/lit/lit) by Google LLC under the [BSD 3-Clause license](Licenses/Lit-LICENSE.txt). The upstream packages are used unmodified as build inputs. Vite generates `frontend-licenses.md` alongside the bundled web files for all dependencies included in the bundle.
