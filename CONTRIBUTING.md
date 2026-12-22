# Contributing

The most useful thing is a result from a provider where something is blocked: open the page *Test a site*, and put what it shows into an issue.

For code: `powershell -ExecutionPolicy Bypass -File build.ps1 -Tests`, then `build\tests.exe`. Please keep to C# 5, because that is what the compiler in Windows knows. There are no dependencies, and there should be none.

- `src/Hello.cs` finds the name of the site and has the methods
- `src/Proxy.cs` is the proxy
- `src/window.xaml` and `src/MainWindow.cs` are the window, `src/Texts.cs` has all texts
- `tests/Tests.cs` has pretended providers. A new method needs one that it passes and the others do not

The proxy must never listen on anything but `127.0.0.1`.
