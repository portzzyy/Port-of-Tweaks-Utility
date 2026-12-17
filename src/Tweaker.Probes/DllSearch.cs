using System.Runtime.InteropServices;

// Windows DLLs are only loaded from System32, never from the folder the app happens to sit in.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
