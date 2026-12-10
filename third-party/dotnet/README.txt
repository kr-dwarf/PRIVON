.NET runtime notices shipped with the PRIVON release ZIP
=========================================================
PRIVON is published self-contained (single file, win-x64). The release ZIP therefore redistributes the .NET runtime and
the WPF native libraries listed in native-dlls.sha256.

  LICENSE.TXT                  MIT License of the .NET runtime (copied unmodified from Microsoft.NETCore.App.Runtime.win-x64 10.0.11)
  THIRD-PARTY-NOTICES.TXT      third-party notices of that runtime pack (copied unmodified, same version)
  native-dlls.sha256           SHA-256 of the five native DLLs in the ZIP. They were checked byte-for-byte against
                               Microsoft.WindowsDesktop.App.Runtime.win-x64 10.0.11 / Microsoft.NETCore.App.Runtime.win-x64 10.0.11
                               and carry valid Microsoft signatures.

tools/publish-release.ps1 copies LICENSE.TXT and THIRD-PARTY-NOTICES.TXT into the ZIP (licenses\ folder) and STOPS if the staged
native DLLs differ from native-dlls.sha256. After a .NET SDK / runtime update, refresh all three files from the new runtime
pack deliberately; do not edit the hashes without re-checking the DLLs.

D3DCompiler_47_cor3.dll and vcruntime140_cor3.dll are Microsoft components that the official .NET desktop runtime ships;
their separate redistribution terms have NOT been independently confirmed by this project (see docs/release-gate.md).
