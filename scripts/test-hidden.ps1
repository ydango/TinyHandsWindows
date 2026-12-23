<#
.SYNOPSIS
    Runs the tests on a hidden desktop, so none of their windows appear on your screen.
.DESCRIPTION
    Windows can have several desktops, and shows one at a time. This makes another one, runs the tests there without
    showing it, and removes it. The two tests that need a taskbar and the one that looks at the screen are skipped there.

    The end-to-end tests can't run this way: Windows sends their mouse movements to the desktop you are looking at.

        .\scripts\test-hidden.ps1
        .\scripts\test-hidden.ps1 --filter FullyQualifiedName~ToolbarTests    # anything dotnet test understands
#>
[CmdletBinding(PositionalBinding = $false)] # or --filter's value would be taken for the time limit
param(
    [string]$Configuration = 'Debug',
    [int]$TimeoutMinutes = 5, # nobody would see an error box that waits for a click
    [Parameter(ValueFromRemainingArguments)][string[]]$MoreArgs
)
$ErrorActionPreference = 'Stop'

Add-Type -TypeDefinition @'
using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

public static class HiddenDesktop
{
    /// Runs a program on a desktop of its own and returns its exit code. Its output goes where ours goes.
    public static int Run(string commandLine, string folder, int timeoutMs)
    {
        string name = "TinyHands-tests-" + Environment.ProcessId;
        IntPtr desktop = CreateDesktop(name, null, IntPtr.Zero, 0, 0x01FF /* everything */, IntPtr.Zero);
        if (desktop == IntPtr.Zero) throw new Win32Exception();
        try
        {
            var start = new STARTUPINFO { cb = Marshal.SizeOf<STARTUPINFO>(), desktop = name, flags = 0x100 /* use these three */ };
            (start.input, start.output, start.error) = (GetStdHandle(-10), GetStdHandle(-11), GetStdHandle(-12));
            if (!CreateProcess(null, new StringBuilder(commandLine), IntPtr.Zero, IntPtr.Zero, true, 0, IntPtr.Zero, folder, ref start, out var made))
                throw new Win32Exception();
            CloseHandle(made.thread);
            try
            {
                if (WaitForSingleObject(made.process, (uint)timeoutMs) != 0)
                {
                    using (var late = Process.GetProcessById(made.processId)) late.Kill(entireProcessTree: true);
                    throw new TimeoutException("The tests took too long and were stopped. One may be waiting in a window you can't see.");
                }
                if (!GetExitCodeProcess(made.process, out int code)) throw new Win32Exception();
                return code;
            }
            finally { CloseHandle(made.process); }
        }
        finally { CloseDesktop(desktop); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct STARTUPINFO
    {
        public int cb; public string reserved, desktop, title;
        public int x, y, width, height, columns, rows, fill, flags;
        public short show, reserved2Size; public IntPtr reserved2, input, output, error;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PROCESS_INFORMATION { public IntPtr process, thread; public int processId, threadId; }

    [DllImport("user32.dll", EntryPoint = "CreateDesktopW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateDesktop(string name, string device, IntPtr mode, int flags, uint access, IntPtr security);
    [DllImport("user32.dll")] private static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("kernel32.dll", EntryPoint = "CreateProcessW", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern bool CreateProcess(string app, StringBuilder commandLine, IntPtr processSecurity, IntPtr threadSecurity, bool inherit,
        uint flags, IntPtr environment, string folder, ref STARTUPINFO start, out PROCESS_INFORMATION made);
    [DllImport("kernel32.dll")] private static extern IntPtr GetStdHandle(int which);
    [DllImport("kernel32.dll")] private static extern uint WaitForSingleObject(IntPtr handle, uint ms);
    [DllImport("kernel32.dll", SetLastError = true)] private static extern bool GetExitCodeProcess(IntPtr process, out int code);
    [DllImport("kernel32.dll")] private static extern bool CloseHandle(IntPtr handle);
}
'@

$root = Split-Path $PSScriptRoot # the repository
# Built here first: the build leaves helper programs running, and those would keep the hidden desktop alive.
dotnet build "$root/TinyHands.slnx" -c $Configuration
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$command = @((Get-Command dotnet -CommandType Application)[0].Source, 'test', "$root/TinyHands.slnx", '-c', $Configuration, '--no-build') + $MoreArgs |
    Where-Object { $_ } | ForEach-Object { '"{0}"' -f $_ }
$endToEnd = $env:TINYHANDS_E2E_TESTS
$env:TINYHANDS_E2E_TESTS = $null # they would move your real mouse
try { $code = [HiddenDesktop]::Run($command -join ' ', $root, $TimeoutMinutes * 60000) }
finally { $env:TINYHANDS_E2E_TESTS = $endToEnd }
exit $code
