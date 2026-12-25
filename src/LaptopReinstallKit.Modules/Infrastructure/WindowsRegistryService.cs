using System.Security;
using LaptopReinstallKit.Core.Abstractions;
using Microsoft.Win32;

namespace LaptopReinstallKit.Modules.Infrastructure;

public sealed class WindowsRegistryService : IRegistryService
{
    public bool SubKeyExists(RegistryHiveKind hive, string subKeyPath)
    {
        try
        {
            using var key = OpenBaseKey(hive).OpenSubKey(subKeyPath, writable: false);
            return key is not null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public void CreateSubKey(RegistryHiveKind hive, string subKeyPath)
    {
        using var key = OpenBaseKey(hive).CreateSubKey(subKeyPath, writable: true)
            ?? throw new InvalidOperationException($"无法创建注册表子键：{hive}\\{subKeyPath}");
    }

    public void DeleteSubKeyTree(RegistryHiveKind hive, string subKeyPath)
    {
        OpenBaseKey(hive).DeleteSubKeyTree(subKeyPath, throwOnMissingSubKey: false);
    }

    public bool ValueExists(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        try
        {
            using var key = OpenBaseKey(hive).OpenSubKey(subKeyPath, writable: false);
            return key?.GetValue(valueName) is not null;
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public object? GetValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        try
        {
            using var key = OpenBaseKey(hive).OpenSubKey(subKeyPath, writable: false);
            return key?.GetValue(valueName);
        }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void SetValue(
        RegistryHiveKind hive,
        string subKeyPath,
        string valueName,
        object value,
        RegistryValueType valueType)
    {
        using var key = OpenBaseKey(hive).CreateSubKey(subKeyPath, writable: true)
            ?? throw new InvalidOperationException($"无法打开或创建注册表键：{hive}\\{subKeyPath}");

        var kind = valueType switch
        {
            RegistryValueType.String => RegistryValueKind.String,
            RegistryValueType.ExpandString => RegistryValueKind.ExpandString,
            RegistryValueType.DWord => RegistryValueKind.DWord,
            RegistryValueType.QWord => RegistryValueKind.QWord,
            _ => RegistryValueKind.String
        };

        key.SetValue(valueName, value, kind);
    }

    public void DeleteValue(RegistryHiveKind hive, string subKeyPath, string valueName)
    {
        using var key = OpenBaseKey(hive).OpenSubKey(subKeyPath, writable: true);
        key?.DeleteValue(valueName, throwOnMissingValue: false);
    }

    private static RegistryKey OpenBaseKey(RegistryHiveKind hive) => hive switch
    {
        RegistryHiveKind.CurrentUser => Registry.CurrentUser,
        RegistryHiveKind.LocalMachine => Registry.LocalMachine,
        _ => throw new ArgumentOutOfRangeException(nameof(hive), hive, null)
    };
}
