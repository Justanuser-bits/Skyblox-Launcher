using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace SkybloxLauncher;

#if WINDOWS_PLATFORM
public static class MemoryPatcher
{
    private const uint PROCESS_QUERY_INFORMATION = 0x0400;
    private const uint PROCESS_VM_READ = 0x0010;
    private const uint PROCESS_VM_WRITE = 0x0020;
    private const uint PROCESS_VM_OPERATION = 0x0008;
    private const uint MEM_COMMIT = 0x1000;
    private const uint PAGE_NOACCESS = 0x01;
    private const uint PAGE_GUARD = 0x100;
    private const uint PAGE_READWRITE = 0x04;

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORY_BASIC_INFORMATION
    {
        public IntPtr BaseAddress;
        public IntPtr AllocationBase;
        public uint AllocationProtect;
        public ushort PartitionId;
        public IntPtr RegionSize;
        public uint State;
        public uint Protect;
        public uint Type;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint dwDesiredAccess, bool bInheritHandle, int dwProcessId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern int VirtualQueryEx(IntPtr hProcess, IntPtr lpAddress, out MEMORY_BASIC_INFORMATION lpBuffer, int dwLength);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool ReadProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesRead);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(IntPtr hProcess, IntPtr lpBaseAddress, byte[] lpBuffer, int dwSize, out IntPtr lpNumberOfBytesWritten);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualProtectEx(IntPtr hProcess, IntPtr lpAddress, IntPtr dwSize, uint flNewProtect, out uint lpflOldProtect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenThread(uint dwDesiredAccess, bool bInheritHandle, uint dwThreadId);

    [DllImport("kernel32.dll")]
    private static extern uint SuspendThread(IntPtr hThread);

    [DllImport("kernel32.dll")]
    private static extern int ResumeThread(IntPtr hThread);

    private const uint THREAD_SUSPEND_RESUME = 0x0002;

    // Freezes every thread in the target process. Used to stall the client before it can reach its
    // own HTTP join / RakNet ticket-verification code, which happens well before the old "wait for
    // Responding + sleep 20s" scan delay ever finished -- the client was always patching too late.
    private static void SuspendAllThreads(Process process)
    {
        process.Refresh();
        foreach (ProcessThread t in process.Threads)
        {
            IntPtr h = OpenThread(THREAD_SUSPEND_RESUME, false, (uint)t.Id);
            if (h == IntPtr.Zero) continue;
            SuspendThread(h);
            CloseHandle(h);
        }
    }

    private static void ResumeAllThreads(Process process)
    {
        process.Refresh();
        foreach (ProcessThread t in process.Threads)
        {
            IntPtr h = OpenThread(THREAD_SUSPEND_RESUME, false, (uint)t.Id);
            if (h == IntPtr.Zero) continue;
            ResumeThread(h);
            CloseHandle(h);
        }
    }

    // Shared DER prefix for any 2048-bit RSA SubjectPublicKeyInfo with exponent
    // 65537 - only the 256 bytes that follow (the modulus) differ between keys.
    private static readonly byte[] Rsa2048Header =
    {
        0x30, 0x82, 0x01, 0x22, 0x30, 0x0d, 0x06, 0x09, 0x2a, 0x86, 0x48, 0x86, 0xf7, 0x0d, 0x01, 0x01,
        0x01, 0x05, 0x00, 0x03, 0x82, 0x01, 0x0f, 0x00, 0x30, 0x82, 0x01, 0x0a, 0x02, 0x82, 0x01, 0x01,
        0x00,
    };

    private static readonly byte[] SkybloxModulus =
    {
        0x93, 0xa0, 0x3e, 0x43, 0x51, 0x8e, 0x1c, 0x31, 0x19, 0xcf, 0x0c, 0xb0, 0x87, 0x49, 0xff, 0x23,
        0x33, 0x3e, 0xe6, 0x80, 0xe7, 0x4c, 0x57, 0xa3, 0xad, 0x8b, 0xcb, 0xb5, 0x87, 0xc8, 0x69, 0x81,
        0xe9, 0xc8, 0xfb, 0x49, 0x7a, 0x74, 0xc1, 0x8c, 0xf8, 0xa2, 0xd7, 0xc1, 0xaf, 0xd1, 0xc5, 0xc2,
        0xfa, 0x4d, 0xa1, 0x06, 0xec, 0xde, 0x59, 0x5c, 0xb3, 0x09, 0x13, 0x5d, 0x1e, 0xc7, 0x03, 0xe9,
        0x84, 0x4e, 0xae, 0xcf, 0xc7, 0xd0, 0xea, 0x33, 0xf2, 0xc8, 0x84, 0x05, 0x1e, 0xdc, 0x79, 0x32,
        0xfe, 0x28, 0xc2, 0xd3, 0x6c, 0xd4, 0xdf, 0x5b, 0x34, 0xb4, 0xa2, 0x84, 0xb0, 0x06, 0x4e, 0xbf,
        0xe5, 0x50, 0x3d, 0x5c, 0x2e, 0x6d, 0x62, 0x20, 0xdf, 0x11, 0x69, 0x65, 0x69, 0xc2, 0x1b, 0x22,
        0x38, 0x6e, 0xed, 0xaf, 0xfd, 0x94, 0x46, 0x12, 0x1c, 0x70, 0x40, 0x19, 0x7c, 0x22, 0xac, 0x4e,
        0xaf, 0xbc, 0x51, 0x10, 0x55, 0x5d, 0x1f, 0x57, 0xc6, 0x4d, 0xbb, 0x16, 0x49, 0x7b, 0x7c, 0xad,
        0xf9, 0xc5, 0xaf, 0x20, 0x70, 0xc0, 0x34, 0x01, 0x9c, 0xbe, 0x35, 0x1c, 0xe8, 0x43, 0x31, 0xa3,
        0xc8, 0x22, 0x0e, 0x04, 0x16, 0xe8, 0x49, 0xb6, 0xdb, 0x9d, 0x9f, 0x71, 0x2c, 0x7e, 0x02, 0x23,
        0x03, 0xda, 0x32, 0x6b, 0x33, 0xe0, 0x37, 0x07, 0x42, 0xe9, 0x5f, 0x0f, 0xc3, 0x30, 0xdd, 0xfa,
        0x3d, 0x44, 0xce, 0x66, 0xb1, 0x0e, 0x79, 0xe4, 0x6c, 0x08, 0x66, 0xd9, 0x03, 0x24, 0xdc, 0x43,
        0x17, 0x00, 0x59, 0xef, 0xaa, 0x46, 0x5e, 0xd5, 0x71, 0x2e, 0x6c, 0x28, 0x82, 0x90, 0x12, 0xa9,
        0x29, 0xbd, 0xf5, 0x41, 0xb0, 0x57, 0x16, 0x96, 0x12, 0x92, 0x85, 0xb4, 0x4e, 0x64, 0xe1, 0xd8,
        0xe0, 0x3e, 0x19, 0x36, 0x70, 0xca, 0x6d, 0x9a, 0x63, 0xd2, 0x7a, 0x5c, 0x86, 0x0d, 0x2b, 0x47,
    };

    private static readonly (byte[] needle, byte[] replacement)[] DomainStrings =
    {
        (System.Text.Encoding.ASCII.GetBytes("roblox.com"), System.Text.Encoding.ASCII.GetBytes("skyblox.co")),
        (System.Text.Encoding.Unicode.GetBytes("roblox.com"), System.Text.Encoding.Unicode.GetBytes("skyblox.co")),
        (System.Text.Encoding.ASCII.GetBytes("rbxcdn.com"), System.Text.Encoding.ASCII.GetBytes("skyblox.co")),
        (System.Text.Encoding.Unicode.GetBytes("rbxcdn.com"), System.Text.Encoding.Unicode.GetBytes("skyblox.co")),
    };

    public static bool PatchesItself(string exePath)
    {
        try
        {
            using var file = File.OpenRead(exePath);
            byte[] headers = new byte[1024];
            int read = file.ReadAtLeast(headers, headers.Length, false);
            return IndexOf(headers, System.Text.Encoding.ASCII.GetBytes(".skyblox"), 0, read) != -1;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public static bool IsPacked(string exePath)
    {
        try
        {
            byte[] data = File.ReadAllBytes(exePath);
            byte[] needle = System.Text.Encoding.ASCII.GetBytes("roblox.com");
            return IndexOf(data, needle, 0) == -1;
        }
        catch
        {
            return false;
        }
    }

    // 2021E embeds several separate CA-bundle-sized clusters (not just one bigger bundle like
    // 2022/2023), so "exclude only the single largest cluster" still leaves bundle noise in.
    // Its real signing keys are reliably isolated in clusters of <=3 members instead.
    public static void ApplyPatches(Process process, int maxWaitMs = 30000, bool strictClusterFilter = false, bool patchRsaKey = true)
    {
        // Let the exe start loading (module mapping, early init) but freeze it before it can get far
        // enough to make its own HTTP join / RakNet ticket calls -- those happen only a few seconds
        // after launch, well before the key table is any use to it. If the key table isn't decrypted
        // yet when we look (e.g. VMProtect hasn't unpacked that section), pulse: resume briefly, then
        // re-freeze and look again, instead of guessing a single fixed delay.
        // 2022/2023 crash when patched this early, so they get a long wait after the window responds.
        if (strictClusterFilter)
        {
            System.Threading.Thread.Sleep(1500);
        }
        else
        {
            var waited = Stopwatch.StartNew();
            while (waited.ElapsedMilliseconds < maxWaitMs)
            {
                process.Refresh();
                if (process.HasExited) return;
                if (process.Responding && process.MainWindowHandle != IntPtr.Zero) break;
                System.Threading.Thread.Sleep(250);
            }
            System.Threading.Thread.Sleep(20000);
            process.Refresh();
            if (process.HasExited) return;
        }
        SuspendAllThreads(process);

        IntPtr hProcess = OpenProcess(
            PROCESS_QUERY_INFORMATION | PROCESS_VM_READ | PROCESS_VM_WRITE | PROCESS_VM_OPERATION,
            false, process.Id);
        if (hProcess == IntPtr.Zero) { ResumeAllThreads(process); return; }

        try
        {
            List<long> keyAddrs = new();
            for (int attempt = 0; attempt < 12; attempt++)
            {
                process.Refresh();
                if (process.HasExited) return;
                keyAddrs = ScanRegions(hProcess, Rsa2048Header);
                if (keyAddrs.Count > 0) break;
                ResumeAllThreads(process);
                System.Threading.Thread.Sleep(300);
                SuspendAllThreads(process);
            }

            if (patchRsaKey)
            {
                int keyAddrCount = 0, keyPatchCount = 0;
                foreach (var addr in SelectSigningKeyAddresses(keyAddrs, strictClusterFilter))
                {
                    keyAddrCount++;
                    if (WriteBytes(hProcess, addr + Rsa2048Header.Length, SkybloxModulus)) keyPatchCount++;
                }
                Console.WriteLine($"DEBUG: found {keyAddrs.Count} raw RSA-2048 header hits, selected {keyAddrCount} as signing keys, patched {keyPatchCount}");
            }
            else
            {
                Console.WriteLine("DEBUG: RSA key patch skipped for this client year");
            }

            foreach (var (needle, replacement) in DomainStrings)
            {
                var domainAddrs = ScanRegions(hProcess, needle);
                int domainPatchCount = 0;
                foreach (var addr in domainAddrs)
                {
                    if (WriteBytes(hProcess, addr, replacement)) domainPatchCount++;
                }
                Console.WriteLine($"DEBUG: domain string '{System.Text.Encoding.ASCII.GetString(needle)}' found {domainAddrs.Count} hits, patched {domainPatchCount}");
            }
        }
        finally
        {
            CloseHandle(hProcess);
            ResumeAllThreads(process);
        }
    }

    // Any Roblox build of this era embeds one data blob of ~20 bundled HTTPS
    // root-CA public keys (tightly packed, consecutive) alongside a small
    // number of unrelated, isolated 2048-bit keys actually used to verify
    // join scripts and signed settings responses. The bundle must be left
    // alone (overwriting it would break real TLS validation); the isolated
    // ones are the real target. Distinguishing them by address rather than a
    // fixed offset is required because ASLR moves everything between runs.
    private static IEnumerable<long> SelectSigningKeyAddresses(List<long> addresses, bool strict = false)
    {
        if (addresses.Count == 0) yield break;

        var sorted = addresses.OrderBy(a => a).ToList();
        var clusters = new List<List<long>>();
        var current = new List<long> { sorted[0] };

        for (int i = 1; i < sorted.Count; i++)
        {
            if (sorted[i] - sorted[i - 1] <= 0x100000)
            {
                current.Add(sorted[i]);
            }
            else
            {
                clusters.Add(current);
                current = new List<long> { sorted[i] };
            }
        }
        clusters.Add(current);

        if (strict)
        {
            foreach (var cluster in clusters)
            {
                if (cluster.Count > 3) continue;
                foreach (var addr in cluster) yield return addr;
            }
            yield break;
        }

        var bundleCluster = clusters.OrderByDescending(c => c.Count).First();
        foreach (var cluster in clusters)
        {
            if (cluster == bundleCluster) continue;
            foreach (var addr in cluster) yield return addr;
        }
    }

    private static List<long> ScanRegions(IntPtr hProcess, byte[] needle)
    {
        var results = new List<long>();
        long addr = 0;
        const long maxAddr = 0x7FFFFFFFFFFF;

        while (addr < maxAddr)
        {
            int ret = VirtualQueryEx(hProcess, (IntPtr)addr, out var mbi, Marshal.SizeOf<MEMORY_BASIC_INFORMATION>());
            if (ret == 0) break;

            long regionSize = (long)mbi.RegionSize;
            if (mbi.State == MEM_COMMIT && (mbi.Protect & PAGE_NOACCESS) == 0 && (mbi.Protect & PAGE_GUARD) == 0 && mbi.Protect != 0 && regionSize > 0)
            {
                byte[] buffer = new byte[regionSize];
                if (ReadProcessMemory(hProcess, mbi.BaseAddress, buffer, buffer.Length, out var bytesRead))
                {
                    int read = (int)bytesRead;
                    int start = 0;
                    while (true)
                    {
                        int idx = IndexOf(buffer, needle, start, read);
                        if (idx == -1) break;
                        results.Add((long)mbi.BaseAddress + idx);
                        start = idx + 1;
                    }
                }
            }

            addr = (long)mbi.BaseAddress + regionSize;
            if (regionSize == 0) addr += 0x1000;
        }

        return results;
    }

    private static bool WriteBytes(IntPtr hProcess, long address, byte[] data)
    {
        IntPtr addr = (IntPtr)address;
        IntPtr size = (IntPtr)data.Length;
        if (!VirtualProtectEx(hProcess, addr, size, PAGE_READWRITE, out var oldProtect)) return false;
        bool ok = WriteProcessMemory(hProcess, addr, data, data.Length, out _);
        VirtualProtectEx(hProcess, addr, size, oldProtect, out _);
        return ok;
    }

    private static int IndexOf(byte[] haystack, byte[] needle, int start, int? length = null)
    {
        int end = (length ?? haystack.Length) - needle.Length;
        for (int i = start; i <= end; i++)
        {
            bool match = true;
            for (int j = 0; j < needle.Length; j++)
            {
                if (haystack[i + j] != needle[j]) { match = false; break; }
            }
            if (match) return i;
        }
        return -1;
    }
}
#endif
