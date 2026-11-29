using System.Runtime.InteropServices;

// Every DLL these tests import is a Windows system DLL, so load them only from System32,
// never from the test folder or the current directory.
[assembly: DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
