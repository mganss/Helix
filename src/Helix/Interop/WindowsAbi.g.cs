// Generated from Windows SDK 10.0.19041.0 headers by scripts/generate-webview-abi.ps1.
// Slots include the inherited IUnknown (and, for WinRT, IInspectable) methods. ABI declarations, not managed wrappers.
namespace Helix.Interop;
internal static class WindowsAbi
{
    internal static class ToastNotificationManagerStatics
    {
        internal static readonly Guid Iid = new(0x50ac103fu, 0xd235, 0x4598, 0xbb, 0xef, 0x98, 0xfe, 0x4d, 0x1a, 0x3a, 0xd4);
        internal const int CreateToastNotifierWithId = 7;
    }
    internal static class ToastNotificationManagerStatics2
    {
        internal static readonly Guid Iid = new(0x7ab93c52u, 0x0e48, 0x4750, 0xba, 0x9d, 0x1a, 0x41, 0x13, 0x98, 0x18, 0x47);
        internal const int get_History = 6;
    }
    internal static class ToastNotificationFactory
    {
        internal static readonly Guid Iid = new(0x04124b20u, 0x82c6, 0x4229, 0xb1, 0x09, 0xfd, 0x9e, 0xd4, 0x66, 0x2b, 0x53);
        internal const int CreateToastNotification = 6;
    }
    internal static class ToastNotification
    {
        internal static readonly Guid Iid = new(0x997e2675u, 0x059e, 0x4e60, 0x8b, 0x06, 0x17, 0x60, 0x91, 0x7c, 0x8b, 0x80);
        internal const int put_ExpirationTime = 7;
    }
    internal static class ToastNotification2
    {
        internal static readonly Guid Iid = new(0x9dfb9fd1u, 0x143a, 0x490e, 0x90, 0xbf, 0xb9, 0xfb, 0xa7, 0x13, 0x2d, 0xe7);
        internal const int put_Tag = 6;
        internal const int get_Tag = 7;
        internal const int put_Group = 8;
        internal const int put_SuppressPopup = 10;
    }
    internal static class ToastNotification4
    {
        internal static readonly Guid Iid = new(0x15154935u, 0x28ea, 0x4727, 0x88, 0xe9, 0xc5, 0x86, 0x80, 0xe2, 0xd1, 0x18);
        internal const int put_Data = 7;
    }
    internal static class ToastNotifier
    {
        internal static readonly Guid Iid = new(0x75927b93u, 0x03f3, 0x41ec, 0x91, 0xd3, 0x6e, 0x5b, 0xac, 0x1b, 0x38, 0xe7);
        internal const int Show = 6;
    }
    internal static class ToastNotifier2
    {
        internal static readonly Guid Iid = new(0x354389c6u, 0x7c01, 0x4bd5, 0x9c, 0x20, 0x60, 0x43, 0x40, 0xcd, 0x2b, 0x74);
        internal const int UpdateWithTagAndGroup = 6;
    }
    internal static class ToastNotificationHistory
    {
        internal static readonly Guid Iid = new(0x5caddc63u, 0x01d3, 0x4c97, 0x98, 0x6f, 0x05, 0x33, 0x48, 0x3f, 0xee, 0x14);
        internal const int RemoveGroupedTagWithId = 8;
        internal const int ClearWithId = 12;
    }
    internal static class ToastNotificationHistory2
    {
        internal static readonly Guid Iid = new(0x3bc3d253u, 0x2f31, 0x4092, 0x91, 0x29, 0x8a, 0xd5, 0xab, 0xf0, 0x67, 0xda);
        internal const int GetHistoryWithId = 7;
    }
    internal static class NotificationData
    {
        internal static readonly Guid Iid = new(0x9ffd2312u, 0x9d6a, 0x4aaf, 0xb6, 0xac, 0xff, 0x17, 0xf0, 0xc1, 0xf2, 0x80);
        internal const int get_Values = 6;
        internal const int put_SequenceNumber = 8;
    }
    internal static class ToastNotificationView
    {
        internal static readonly Guid Iid = new(0xa819f3deu, 0x60aa, 0x5159, 0x84, 0x07, 0xf0, 0xa7, 0xfb, 0x1f, 0x68, 0x32);
        internal const int GetAt = 6;
        internal const int get_Size = 7;
    }
    internal static class StringMap
    {
        internal static readonly Guid Iid = new(0xf6d1f700u, 0x49c2, 0x52ae, 0x81, 0x54, 0x82, 0x6f, 0x99, 0x08, 0x77, 0x3c);
        internal const int Insert = 10;
    }
    internal static class DateTimeReference
    {
        internal static readonly Guid Iid = new(0x5541d8a7u, 0x497c, 0x5aa4, 0x86, 0xfc, 0x77, 0x13, 0xad, 0xbf, 0x2a, 0x2c);
    }
    internal static class PropertyValueStatics
    {
        internal static readonly Guid Iid = new(0x629bdbc8u, 0xd932, 0x4ff4, 0x96, 0xb9, 0x8d, 0x96, 0xc5, 0xc1, 0xe8, 0x58);
        internal const int CreateDateTime = 21;
    }
    internal static class XmlDocument
    {
        internal static readonly Guid Iid = new(0xf7f3a506u, 0x1e87, 0x42d6, 0xbc, 0xfb, 0xb8, 0xc8, 0x09, 0xfa, 0x54, 0x94);
    }
    internal static class XmlDocumentIO
    {
        internal static readonly Guid Iid = new(0x6cd0e74eu, 0xee65, 0x4489, 0x9e, 0xbf, 0xca, 0x43, 0xe8, 0x7b, 0xa6, 0x37);
        internal const int LoadXml = 6;
    }
    internal static class NotificationActivationCallback
    {
        internal static readonly Guid Iid = new(0x53E31837u, 0x6600, 0x4A81, 0x93, 0x95, 0x75, 0xCF, 0xFE, 0x74, 0x6F, 0x94);
        internal const int Activate = 3;
    }
    internal static class ClassFactory
    {
        internal static readonly Guid Iid = new(0x00000001u, 0x0000, 0x0000, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46);
        internal const int CreateInstance = 3;
        internal const int LockServer = 4;
    }
    internal static class WICImagingFactory
    {
        internal static readonly Guid Iid = new(0xec5ec8a9u, 0xc395, 0x4314, 0x9c, 0x77, 0x54, 0xd7, 0xa9, 0x35, 0xff, 0x70);
        internal const int CreateDecoderFromStream = 4;
        internal const int CreateFormatConverter = 10;
        internal const int CreateEncoder = 8;
    }
    internal static class WICBitmapDecoder
    {
        internal static readonly Guid Iid = new(0x9EDDE9E7u, 0x8DEE, 0x47ea, 0x99, 0xDF, 0xE6, 0xFA, 0xF2, 0xED, 0x44, 0xBF);
        internal const int GetFrame = 13;
    }
    internal static class WICFormatConverter
    {
        internal static readonly Guid Iid = new(0x00000301u, 0xa8f2, 0x4877, 0xba, 0x0a, 0xfd, 0x2b, 0x66, 0x45, 0xfb, 0x94);
        internal const int GetSize = 3;
        internal const int CopyPixels = 7;
        internal const int Initialize = 8;
    }
    internal static class WICBitmapEncoder
    {
        internal static readonly Guid Iid = new(0x00000103u, 0xa8f2, 0x4877, 0xba, 0x0a, 0xfd, 0x2b, 0x66, 0x45, 0xfb, 0x94);
        internal const int Initialize = 3;
        internal const int CreateNewFrame = 10;
        internal const int Commit = 11;
    }
    internal static class WICBitmapFrameEncode
    {
        internal static readonly Guid Iid = new(0x00000105u, 0xa8f2, 0x4877, 0xba, 0x0a, 0xfd, 0x2b, 0x66, 0x45, 0xfb, 0x94);
        internal const int Initialize = 3;
        internal const int SetSize = 4;
        internal const int SetPixelFormat = 6;
        internal const int WriteSource = 11;
        internal const int Commit = 12;
    }
    internal static class Stream
    {
        internal static readonly Guid Iid = new(0x0000000cu, 0x0000, 0x0000, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46);
        internal const int Read = 3;
        internal const int Seek = 5;
    }
    internal static class FileOperation
    {
        internal static readonly Guid Iid = new(0x947aab5fu, 0x0a5c, 0x4c13, 0xb4, 0xd6, 0x4b, 0xf7, 0x83, 0x6f, 0xc9, 0xf8);
        internal const int Advise = 3;
        internal const int SetOperationFlags = 5;
        internal const int DeleteItem = 18;
        internal const int PerformOperations = 21;
        internal const int GetAnyOperationsAborted = 22;
    }
    internal static class FileOperationProgressSink
    {
        internal static readonly Guid Iid = new(0x04b0f1a7u, 0x9490, 0x44bc, 0x96, 0xe1, 0x42, 0x96, 0xa3, 0x12, 0x52, 0xe2);
        internal const int PreDeleteItem = 11;
        internal const int ResumeTimer = 18;
    }
    internal static class ShellItem
    {
        internal static readonly Guid Iid = new(0x43826d1eu, 0xe718, 0x42ee, 0xbc, 0x55, 0xa1, 0xe2, 0x61, 0xc3, 0x7b, 0xfe);
    }
    internal static class DropSource
    {
        internal static readonly Guid Iid = new(0x00000121u, 0x0000, 0x0000, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46);
        internal const int QueryContinueDrag = 3;
        internal const int GiveFeedback = 4;
    }
    internal static class DataObject
    {
        internal static readonly Guid Iid = new(0x0000010eu, 0x0000, 0x0000, 0xC0, 0x00, 0x00, 0x00, 0x00, 0x00, 0x00, 0x46);
        internal const int GetData = 3;
    }
    internal static class DragSourceHelper
    {
        internal static readonly Guid Iid = new(0xDE5BF786u, 0x477A, 0x11D2, 0x83, 0x9D, 0x00, 0xC0, 0x4F, 0xD9, 0x18, 0xD0);
        internal const int InitializeFromWindow = 4;
    }
    internal static class Guids
    {
        internal static readonly Guid ImagingFactory = new(0xcacaf262u, 0x9370, 0x4615, 0xa1, 0x3b, 0x9f, 0x55, 0x39, 0xda, 0x4c, 0x0a);
        internal static readonly Guid ContainerFormatPng = new(0x1b7cfaf4u, 0x713f, 0x473c, 0xbb, 0xcd, 0x61, 0x37, 0x42, 0x5f, 0xae, 0xaf);
        internal static readonly Guid PixelFormat32bppBGRA = new(0x6fddc324u, 0x4e03, 0x4bfe, 0xb1, 0x85, 0x3d, 0x77, 0x76, 0x8d, 0xc9, 0x0f);
        internal static readonly Guid DragDropHelper = new(0x4657278au, 0x411b, 0x11d2, 0x83, 0x9a, 0x00, 0xc0, 0x4f, 0xd9, 0x18, 0xd0);
        internal static readonly Guid FileOperation = new(0x3ad05575u, 0x8857, 0x4850, 0x92, 0x77, 0x11, 0xb8, 0x5b, 0xdb, 0x8e, 0x09);
    }
}
