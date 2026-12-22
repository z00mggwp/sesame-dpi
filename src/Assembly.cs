using System.Reflection;
using System.Runtime.Versioning;

[assembly: AssemblyTitle("SesameDPI")]
[assembly: AssemblyProduct("SesameDPI")]
[assembly: AssemblyDescription("Opens sites that are blocked by deep packet inspection")]
[assembly: AssemblyCopyright("MIT License")]
[assembly: AssemblyVersion("0.1.0.0")]
[assembly: AssemblyFileVersion("0.1.0.0")]
// Without this, Windows runs the program with the rules of 2010, and TLS 1.2 is off
[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]
