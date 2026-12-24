using System.Runtime.InteropServices;

// The app's own imports are all of Windows: looked for in its system folder only, not beside the exe. No effect on a Mac.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
