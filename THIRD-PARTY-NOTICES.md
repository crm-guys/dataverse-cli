# Third-party notices

## Microsoft Dataverse SDK

The `dv` package contains unmodified copies of `Microsoft.Xrm.Sdk.dll` and `Microsoft.Crm.Sdk.Proxy.dll`, in the folder `sdk`, from the NuGet package [Microsoft.PowerPlatform.Dataverse.Client](https://www.nuget.org/packages/Microsoft.PowerPlatform.Dataverse.Client).

Copyright (c) Microsoft Corporation. All rights reserved.

The MIT license of `dv` does not cover these files. They are licensed under the [Microsoft Software License Terms for the Power Apps and Dynamics 365 SDKs](https://go.microsoft.com/fwlink/?linkid=2108407). By using or distributing `dv` with them, you agree to terms that protect them and Microsoft at least as much as those license terms do. `dv` does not come from Microsoft and is not endorsed by Microsoft.

## Projects `dv plugin`, `dv webresource`, `dv typescript` and `CrmGuys.Dataverse.Plugins` are based on

`dv plugin` and the package `CrmGuys.Dataverse.Plugins` follow the design of the projects below and use the same registration formats. Parts of their code are based on theirs. `dv webresource` follows the design of the web resource sync in XrmSync. `dv typescript` is a port of XrmDefinitelyTyped to C#, and the declarations of the Client API and of XrmQuery that it writes come from there.

### XrmSync

https://github.com/context-and-oss/XrmSync

MIT License

Copyright (c) 2025-2026 Context& A/S

### XrmPluginCore

https://github.com/context-and-oss/XrmPluginCore

MIT License

Copyright (c) 2025 Context& A/S

### Daxif

https://github.com/delegateas/Daxif

The MIT License (MIT)

Copyleft (ɔ) 2016 Delegate A/S

### XrmDefinitelyTyped

https://github.com/context-and-oss/XrmDefinitelyTyped

MIT License

Copyright (c) 2017 Delegate A/S

### License text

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
