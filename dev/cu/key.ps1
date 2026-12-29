# 键盘按住辅助（配合 cu.ps1 使用）：dot-source 后可用 KeyDown/KeyUp/KeyHold
Add-Type -TypeDefinition @"
using System;
using System.Runtime.InteropServices;
public static class KeyCtl
{
    [DllImport("user32.dll")] public static extern void keybd_event(byte vk, byte scan, uint flags, UIntPtr extra);
    public static byte Vk(string key)
    {
        if (key.Length == 1) return (byte)char.ToUpperInvariant(key[0]);
        switch (key.ToLowerInvariant())
        {
            case "space": return 0x20;
            case "up": return 0x26;
            case "down": return 0x28;
            case "left": return 0x25;
            case "right": return 0x27;
            case "escape": return 0x1B;
            case "tab": return 0x09;
            case "shift": return 0x10;
            case "ctrl": return 0x11;
            case "alt": return 0x12;
        }
        return 0;
    }
    public static void Down(string key) { byte vk = Vk(key); if (vk != 0) keybd_event(vk, 0, 0, UIntPtr.Zero); }
    public static void Up(string key) { byte vk = Vk(key); if (vk != 0) keybd_event(vk, 0, 2, UIntPtr.Zero); }
}
"@
function KeyDown([string]$k) { [KeyCtl]::Down($k); Write-Output ("KEYDOWN " + $k) }
function KeyUp([string]$k) { [KeyCtl]::Up($k); Write-Output ("KEYUP " + $k) }
function KeyHold([string]$k, [int]$ms) { [KeyCtl]::Down($k); Start-Sleep -Milliseconds $ms; [KeyCtl]::Up($k); Write-Output ("KEYHOLD " + $k + " " + $ms) }
