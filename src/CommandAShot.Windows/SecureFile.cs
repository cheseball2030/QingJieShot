using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CommandAShot.Windows;

public static class SecureFile
{
	public static bool WritePng(string path, Bitmap image)
	{
		using (FileStream fileStream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
		{
			image.Save(fileStream, ImageFormat.Png);
			fileStream.Flush(flushToDisk: true);
		}
		return TryHardenAcl(path);
	}

	public static bool TryHardenAcl(string path)
	{
		try
		{
			FileInfo fileInfo = new FileInfo(path);
			FileSecurity accessControl = fileInfo.GetAccessControl();
			accessControl.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
			using var current = WindowsIdentity.GetCurrent();
			var user = current.User;
			if (user == null)
			{
				return false;
			}
			accessControl.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl, AccessControlType.Allow));
			SecurityIdentifier identity = new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null);
			accessControl.AddAccessRule(new FileSystemAccessRule(identity, FileSystemRights.FullControl, AccessControlType.Allow));
			fileInfo.SetAccessControl(accessControl);
			return true;
		}
		catch (Exception ex) when (((ex is UnauthorizedAccessException || ex is IOException || ex is PlatformNotSupportedException || ex is InvalidOperationException) ? 1 : 0) != 0)
		{
			return false;
		}
	}
}

