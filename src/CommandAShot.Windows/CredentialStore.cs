using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;

namespace CommandAShot.Windows;

public static class CredentialStore
{
	[StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
	private struct Credential
	{
		public uint Flags;

		public uint Type;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string TargetName;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? Comment;

		public FILETIME LastWritten;

		public uint CredentialBlobSize;

		public nint CredentialBlob;

		public uint Persist;

		public uint AttributeCount;

		public nint Attributes;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string? TargetAlias;

		[MarshalAs(UnmanagedType.LPWStr)]
		public string UserName;
	}

	public const string DeepSeekTarget = "CommandAShot/DeepSeek";

	public const string OpenRouterTarget = "CommandAShot/OpenRouter";

	private const uint CredentialTypeGeneric = 1u;

	private const uint CredentialPersistLocalMachine = 2u;

	private const int ErrorNotFound = 1168;

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool CredWriteW(ref Credential credential, uint flags);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool CredReadW(string target, uint type, uint flags, out nint credential);

	[DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
	private static extern bool CredDeleteW(string target, uint type, uint flags);

	[DllImport("advapi32.dll")]
	private static extern void CredFree(nint buffer);

	public static void Save(string secret, string target = "CommandAShot/DeepSeek")
	{
		if (string.IsNullOrWhiteSpace(secret))
		{
			throw new ArgumentException("Key 为空。", "secret");
		}
		byte[] bytes = Encoding.Unicode.GetBytes(secret.Trim());
		nint num = Marshal.AllocHGlobal(bytes.Length);
		try
		{
			Marshal.Copy(bytes, 0, num, bytes.Length);
			Credential credential = default(Credential);
			credential.Type = 1u;
			credential.TargetName = target;
			credential.CredentialBlobSize = (uint)bytes.Length;
			credential.CredentialBlob = num;
			credential.Persist = 2u;
			credential.UserName = ((target == "CommandAShot/OpenRouter") ? "OpenRouter" : "DeepSeek");
			Credential credential2 = credential;
			if (!CredWriteW(ref credential2, 0u))
			{
				throw new Win32Exception(Marshal.GetLastWin32Error(), "无法保存到 Windows 凭据管理器。");
			}
		}
		finally
		{
			Marshal.FreeHGlobal(num);
		}
	}

	public static string? Load(string target = "CommandAShot/DeepSeek")
	{
		if (!CredReadW(target, 1u, 0u, out var credential))
		{
			int lastWin32Error = Marshal.GetLastWin32Error();
			if (lastWin32Error == 1168)
			{
				return null;
			}
			throw new Win32Exception(lastWin32Error, "无法读取 Windows 凭据管理器。");
		}
		try
		{
			Credential credential2 = Marshal.PtrToStructure<Credential>(credential);
			if (credential2.CredentialBlobSize == 0 || credential2.CredentialBlob == IntPtr.Zero)
			{
				return null;
			}
			return Marshal.PtrToStringUni(credential2.CredentialBlob, (int)(credential2.CredentialBlobSize / 2));
		}
		finally
		{
			CredFree(credential);
		}
	}

	public static bool HasKey(string target = "CommandAShot/DeepSeek")
	{
		try
		{
			return Load(target) != null;
		}
		catch (Exception)
		{
			return false;
		}
	}

	public static void Delete(string target = "CommandAShot/DeepSeek")
	{
		if (!CredDeleteW(target, 1u, 0u))
		{
			int lastWin32Error = Marshal.GetLastWin32Error();
			if (lastWin32Error != 1168)
			{
				throw new Win32Exception(lastWin32Error, "无法删除 Windows 凭据管理器中的 Key。");
			}
		}
	}
}
