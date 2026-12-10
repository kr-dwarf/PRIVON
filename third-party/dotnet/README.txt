Microsoft / .NET notices shipped with the PRIVON release ZIP
=============================================================
PRIVON is published self-contained (single file, win-x64). The release ZIP therefore redistributes the .NET runtime and the WPF
native libraries listed in native-dlls.sha256. They are NOT all under one license (source: Microsoft, "License information for
.NET on Windows", https://github.com/dotnet/core/blob/main/license-information-windows.md, read 2026-12-10):

  .NET Library License : the runtime embedded in PRIVON.exe, PresentationNative_cor3.dll, vcruntime140_cor3.dll, wpfgfx_cor3.dll
  Windows SDK License  : D3DCompiler_47_cor3.dll
  MIT                  : everything else (managed libraries, PenImc_cor3.dll)

Files here:
  dotnet-library-license.txt    .NET Library License text (as published by Microsoft, retrieved 2026-12-10)
  windows-sdk-license.txt       Windows SDK license text (as published by Microsoft, retrieved 2026-12-10)
  LICENSE.TXT                   MIT License of .NET (copied unmodified from Microsoft.NETCore.App.Runtime.win-x64 10.0.11)
  THIRD-PARTY-NOTICES.TXT       third-party notices of that runtime pack (copied unmodified, same version)
  MICROSOFT-COMPONENTS.txt      PRIVON's own statement: which file is under which terms, the end-user terms the Microsoft licenses
                                require, and the crash-report note
  native-dlls.sha256            SHA-256 of the five native DLLs in the ZIP. Checked byte-for-byte against
                                Microsoft.WindowsDesktop.App.Runtime.win-x64 / Microsoft.NETCore.App.Runtime.win-x64 10.0.11;
                                all carry valid Microsoft signatures.

tools/publish-release.ps1 copies the notice files into the ZIP (licenses\ folder) and STOPS if the staged native DLLs differ from
native-dlls.sha256. After a .NET SDK / runtime update refresh these files from the new runtime pack and the current Microsoft
pages deliberately; do not edit the hashes without re-checking the DLLs.

Obligations that documentation cannot discharge (they follow from distributing a self-contained build): the .NET Library License
and the Windows SDK License require the distributor to indemnify Microsoft for claims related to the distribution or use of the
distributor's application. Microsoft's license texts, not this file, govern.
