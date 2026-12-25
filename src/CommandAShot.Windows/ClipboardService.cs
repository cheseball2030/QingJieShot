using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CommandAShot.Windows;

public static class ClipboardService
{
	internal const string ExcludeFromMonitor = "ExcludeClipboardContentFromMonitorProcessing";

	internal const string CanIncludeInHistory = "CanIncludeInClipboardHistory";

	internal const string CanUploadToCloud = "CanUploadToCloudClipboard";

	internal static DataObject BuildImageData(Bitmap image, byte[] png)
	{
		DataObject dataObject = new DataObject();
		dataObject.SetData("PNG", autoConvert: false, new MemoryStream(png, writable: false));
		dataObject.SetImage(image);
		using (MemoryStream memoryStream = new MemoryStream())
		{
			image.Save(memoryStream, ImageFormat.Bmp);
			byte[] array = memoryStream.ToArray();
			if (array.Length > 14)
			{
				dataObject.SetData(DataFormats.Dib, autoConvert: false, new MemoryStream(array[14..], writable: false));
			}
		}
		AddPrivacyFormats(dataObject);
		return dataObject;
	}

	internal static DataObject BuildTextData(string text)
	{
		DataObject dataObject = new DataObject();
		dataObject.SetData(DataFormats.UnicodeText, autoConvert: false, text);
		dataObject.SetData(DataFormats.Text, autoConvert: false, text);
		AddPrivacyFormats(dataObject);
		return dataObject;
	}

	public static bool TrySet(DataObject data)
	{
		try
		{
			Clipboard.SetDataObject(data, copy: true);
			return true;
		}
		catch (ExternalException)
		{
			return false;
		}
	}

	public static bool TrySetText(string text)
	{
		if (string.IsNullOrEmpty(text))
		{
			return false;
		}
		return TrySet(BuildTextData(text));
	}

	public static void Clear()
	{
		try
		{
			Clipboard.Clear();
		}
		catch (ExternalException)
		{
		}
	}

	private static void AddPrivacyFormats(DataObject data)
	{
		byte[] bytes = BitConverter.GetBytes(0);
		data.SetData("ExcludeClipboardContentFromMonitorProcessing", autoConvert: false, new MemoryStream(bytes, writable: false));
		data.SetData("CanIncludeInClipboardHistory", autoConvert: false, new MemoryStream(bytes, writable: false));
		data.SetData("CanUploadToCloudClipboard", autoConvert: false, new MemoryStream(bytes, writable: false));
	}
}
