using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Helix.Interop.Mac;

/// <summary>The Objective-C runtime, Foundation and AppKit through <c>objc_msgSend</c> cast to the signature of each call: the
/// macOS host's equivalent of the COM vtable calls on Windows. Selectors and classes are looked up by name; structs follow the
/// platform ABI (on x64, methods returning a CGRect go through <c>objc_msgSend_stret</c>).</summary>
internal static unsafe partial class ObjC
{
    private const string Runtime = "/usr/lib/libobjc.A.dylib";
    private const string System = "/usr/lib/libSystem.B.dylib";
    internal const string Foundation = "/System/Library/Frameworks/Foundation.framework/Foundation";
    internal const string AppKit = "/System/Library/Frameworks/AppKit.framework/AppKit";
    internal const string WebKit = "/System/Library/Frameworks/WebKit.framework/WebKit";
    internal const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";

    private static readonly nint runtime = NativeLibrary.Load(Runtime);
    internal static readonly nint MsgSend = NativeLibrary.GetExport(runtime, "objc_msgSend");
    private static readonly nint msgSendSuper = NativeLibrary.GetExport(runtime, "objc_msgSendSuper");
    private static readonly nint msgSendStret = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? NativeLibrary.GetExport(runtime, "objc_msgSend_stret") : 0;
    private static readonly nint system = NativeLibrary.Load(System);
    private static nint appKit, webKit;

    /// <summary>Loads AppKit and WebKit, whose classes the runtime only knows once they are loaded.</summary>
    internal static void LoadFrameworks()
    {
        if (appKit != 0) return;
        NativeLibrary.Load(Foundation);
        appKit = NativeLibrary.Load(AppKit);
        webKit = NativeLibrary.Load(WebKit);
    }

    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getClass(string name);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint sel_registerName(string name);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_allocateClassPair(nint superclass, string name, nint extraBytes);
    [LibraryImport(Runtime)] private static partial void objc_registerClassPair(nint cls);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial byte class_addMethod(nint cls, nint selector, nint implementation, string types);
    [LibraryImport(Runtime, StringMarshalling = StringMarshalling.Utf8)] private static partial nint objc_getProtocol(string name);
    [LibraryImport(Runtime)] private static partial byte class_addProtocol(nint cls, nint protocol);
    [LibraryImport(Runtime)] internal static partial nint objc_autoreleasePoolPush();
    [LibraryImport(Runtime)] internal static partial void objc_autoreleasePoolPop(nint pool);
    [LibraryImport(System)] private static partial void _Block_release(nint block);
    [LibraryImport(System)] internal static partial void dispatch_async_f(nint queue, nint context, delegate* unmanaged<nint, void> work);
    [LibraryImport(System)] internal static partial void dispatch_after_f(ulong when, nint queue, nint context, delegate* unmanaged<nint, void> work);
    [LibraryImport(System)] internal static partial ulong dispatch_time(ulong when, long delta);
    [LibraryImport(System)] internal static partial int pthread_main_np();
    /// <summary>The main dispatch queue (dispatch_get_main_queue() is a macro for its address).</summary>
    internal static readonly nint MainQueue = NativeLibrary.GetExport(system, "_dispatch_main_q");

    private static readonly Dictionary<string, nint> classes = new(StringComparer.Ordinal), selectors = new(StringComparer.Ordinal);
    /// <summary>A class by name; throws when the runtime does not know it, so a missing class is not a call on nil.</summary>
    internal static nint Class(string name)
    {
        lock (classes)
        {
            if (classes.TryGetValue(name, out var cls)) return cls;
            cls = objc_getClass(name);
            if (cls == 0) throw new PlatformNotSupportedException($"This macOS has no {name} class.");
            return classes[name] = cls;
        }
    }
    internal static nint Sel(string name)
    {
        lock (selectors)
        {
            if (!selectors.TryGetValue(name, out var selector)) selectors[name] = selector = sel_registerName(name);
            return selector;
        }
    }
    /// <summary>Whether an object or class answers a selector, for methods newer than the oldest supported macOS.</summary>
    internal static bool Responds(nint receiver, string selector) => receiver != 0 && Bool(receiver, "respondsToSelector:", Sel(selector));

    // objc_msgSend with the arguments of each call. Methods returning void, objects, integers or BOOL all use the nint overloads.
    internal static nint Send(nint r, string s) => ((delegate* unmanaged<nint, nint, nint>)MsgSend)(r, Sel(s));
    internal static nint Send(nint r, string s, nint a) => ((delegate* unmanaged<nint, nint, nint, nint>)MsgSend)(r, Sel(s), a);
    internal static nint Send(nint r, string s, nint a, nint b) => ((delegate* unmanaged<nint, nint, nint, nint, nint>)MsgSend)(r, Sel(s), a, b);
    internal static nint Send(nint r, string s, nint a, nint b, nint c) => ((delegate* unmanaged<nint, nint, nint, nint, nint, nint>)MsgSend)(r, Sel(s), a, b, c);
    internal static nint Send(nint r, string s, nint a, nint b, nint c, nint d) => ((delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint>)MsgSend)(r, Sel(s), a, b, c, d);
    internal static nint Send(nint r, string s, nint a, nint b, nint c, nint d, nint e) => ((delegate* unmanaged<nint, nint, nint, nint, nint, nint, nint, nint>)MsgSend)(r, Sel(s), a, b, c, d, e);
    internal static nint Send(nint r, string s, double a) => ((delegate* unmanaged<nint, nint, double, nint>)MsgSend)(r, Sel(s), a);
    internal static nint Send(nint r, string s, double a, double b, double c, double d) => ((delegate* unmanaged<nint, nint, double, double, double, double, nint>)MsgSend)(r, Sel(s), a, b, c, d);
    internal static nint Send(nint r, string s, CGRect a) => ((delegate* unmanaged<nint, nint, CGRect, nint>)MsgSend)(r, Sel(s), a);
    internal static nint Send(nint r, string s, CGRect a, nint b) => ((delegate* unmanaged<nint, nint, CGRect, nint, nint>)MsgSend)(r, Sel(s), a, b);
    internal static nint Send(nint r, string s, CGRect a, nint b, nint c) => ((delegate* unmanaged<nint, nint, CGRect, nint, nint, nint>)MsgSend)(r, Sel(s), a, b, c);
    internal static nint Send(nint r, string s, CGRect a, nint b, nint c, nint d) => ((delegate* unmanaged<nint, nint, CGRect, nint, nint, nint, nint>)MsgSend)(r, Sel(s), a, b, c, d);
    internal static nint Send(nint r, string s, CGSize a) => ((delegate* unmanaged<nint, nint, CGSize, nint>)MsgSend)(r, Sel(s), a);
    internal static nint Send(nint r, string s, CGPoint a) => ((delegate* unmanaged<nint, nint, CGPoint, nint>)MsgSend)(r, Sel(s), a);
    internal static nint Send(nint r, string s, nint a, CGPoint b, nint c) => ((delegate* unmanaged<nint, nint, nint, CGPoint, nint, nint>)MsgSend)(r, Sel(s), a, b, c);
    internal static nint Send(nint r, string s, nint a, CGRect b) => ((delegate* unmanaged<nint, nint, nint, CGRect, nint>)MsgSend)(r, Sel(s), a, b);
    internal static nint Send(nint r, string s, nint a, NSRange b) => ((delegate* unmanaged<nint, nint, nint, NSRange, nint>)MsgSend)(r, Sel(s), a, b);
    internal static bool Bool(nint r, string s) => (byte)Send(r, s) != 0;
    internal static bool Bool(nint r, string s, nint a) => (byte)Send(r, s, a) != 0;
    internal static double Double(nint r, string s) => ((delegate* unmanaged<nint, nint, double>)MsgSend)(r, Sel(s));
    internal static CGSize Size(nint r, string s) => ((delegate* unmanaged<nint, nint, CGSize>)MsgSend)(r, Sel(s));
    internal static CGPoint Point(nint r, string s) => ((delegate* unmanaged<nint, nint, CGPoint>)MsgSend)(r, Sel(s));
    internal static CGPoint Point(nint r, string s, CGPoint a, nint b) => ((delegate* unmanaged<nint, nint, CGPoint, nint, CGPoint>)MsgSend)(r, Sel(s), a, b);
    internal static CGRect Rect(nint r, string s) => msgSendStret != 0
        ? ((delegate* unmanaged<nint, nint, CGRect>)msgSendStret)(r, Sel(s))
        : ((delegate* unmanaged<nint, nint, CGRect>)MsgSend)(r, Sel(s));
    internal static CGRect Rect(nint r, string s, CGRect a, nint b) => msgSendStret != 0
        ? ((delegate* unmanaged<nint, nint, CGRect, nint, CGRect>)msgSendStret)(r, Sel(s), a, b)
        : ((delegate* unmanaged<nint, nint, CGRect, nint, CGRect>)MsgSend)(r, Sel(s), a, b);
    internal static bool Yes(bool value) => value;
    internal static nint B(bool value) => value ? 1 : 0;

    /// <summary>Calls the superclass's implementation, from a method a Helix subclass overrides.</summary>
    internal static nint Super(nint receiver, nint superclass, string selector, nint a)
    {
        var super = new ObjCSuper { Receiver = receiver, SuperClass = superclass };
        return ((delegate* unmanaged<ObjCSuper*, nint, nint, nint>)msgSendSuper)(&super, Sel(selector), a);
    }
    [StructLayout(LayoutKind.Sequential)] private struct ObjCSuper { internal nint Receiver, SuperClass; }

    internal static nint New(string cls) => Send(Send(Class(cls), "alloc"), "init");
    internal static nint Autorelease(nint value) => value == 0 ? 0 : Send(value, "autorelease");
    internal static void Release(nint value) { if (value != 0) Send(value, "release"); }
    internal static nint Retain(nint value) => value == 0 ? 0 : Send(value, "retain");

    /// <summary>An autoreleased NSString.</summary>
    internal static nint Str(string? text)
    {
        if (text is null) return 0;
        fixed (char* chars = text)
            return Send(Class("NSString"), "stringWithCharacters:length:", (nint)chars, text.Length);
    }
    internal static string? String(nint value)
    {
        if (value == 0) return null;
        var length = (int)Send(value, "length");
        if (length == 0) return "";
        var text = new string('\0', length);
        fixed (char* chars = text) Send(value, "getCharacters:range:", (nint)chars, new NSRange { Location = 0, Length = (nuint)length });
        return text;
    }
    /// <summary>The NSString* an exported constant (such as NSPrintSaveJob) points to.</summary>
    internal static nint Constant(string library, string name)
    {
        LoadFrameworks();
        var handle = library == AppKit ? appKit : library == WebKit ? webKit : NativeLibrary.Load(library);
        return *(nint*)NativeLibrary.GetExport(handle, name);
    }
    internal static nint Number(long value) => Send(Class("NSNumber"), "numberWithLongLong:", (nint)value);
    internal static nint Number(bool value) => Send(Class("NSNumber"), "numberWithBool:", B(value));
    internal static nint Url(string text) => Send(Class("NSURL"), "URLWithString:", Str(text));
    internal static nint FileUrl(string path) => Send(Class("NSURL"), "fileURLWithPath:", Str(path));
    internal static string? UrlText(nint url) => url == 0 ? null : String(Send(url, "absoluteString"));
    internal static string? UrlPath(nint url) => url == 0 ? null : String(Send(url, "path"));
    internal static nint Data(ReadOnlySpan<byte> bytes)
    {
        fixed (byte* data = bytes) return Send(Class("NSData"), "dataWithBytes:length:", (nint)data, bytes.Length);
    }
    internal static byte[] Bytes(nint data)
    {
        if (data == 0) return [];
        var length = (int)Send(data, "length");
        return length == 0 ? [] : new ReadOnlySpan<byte>((void*)Send(data, "bytes"), length).ToArray();
    }
    /// <summary>An autoreleased NSArray of the objects.</summary>
    internal static nint Array(ReadOnlySpan<nint> items)
    {
        fixed (nint* objects = items) return Send(Class("NSArray"), "arrayWithObjects:count:", (nint)objects, items.Length);
    }
    internal static int Count(nint array) => array == 0 ? 0 : (int)Send(array, "count");
    internal static nint Item(nint array, int index) => Send(array, "objectAtIndex:", index);
    internal static nint Dictionary(ReadOnlySpan<nint> keys, ReadOnlySpan<nint> values)
    {
        fixed (nint* k = keys) fixed (nint* v = values)
            return Send(Class("NSDictionary"), "dictionaryWithObjects:forKeys:count:", (nint)v, (nint)k, keys.Length);
    }
    /// <summary>The description of an NSError, or of null.</summary>
    internal static string ErrorText(nint error) => error == 0 ? "unknown error" : String(Send(error, "localizedDescription")) ?? "unknown error";
    internal static long ErrorCode(nint error) => error == 0 ? 0 : Send(error, "code");

    /// <summary>A JSON text of a value WebKit returned (an NSString, NSNumber, NSArray, NSDictionary or NSNull), or null.</summary>
    internal static string? Json(nint value)
    {
        if (value == 0) return null;
        nint error = 0;
        var data = Send(Class("NSJSONSerialization"), "dataWithJSONObject:options:error:", value, 4 | 8, (nint)(&error)); // NSJSONWritingFragmentsAllowed | WithoutEscapingSlashes
        return data == 0 ? null : global::System.Text.Encoding.UTF8.GetString(Bytes(data));
    }

    /// <summary>Defines a subclass with methods and protocols; the methods are unmanaged function pointers taking self and _cmd
    /// first. Returns the existing class when it was defined before.</summary>
    internal static nint DefineClass(string name, string superclass, ReadOnlySpan<string> protocols, ReadOnlySpan<(string Selector, nint Implementation, string Types)> methods)
    {
        var existing = objc_getClass(name);
        if (existing != 0) return existing;
        var cls = objc_allocateClassPair(Class(superclass), name, 0);
        foreach (var protocol in protocols) if (objc_getProtocol(protocol) is not 0 and var p) class_addProtocol(cls, p);
        foreach (var (selector, implementation, types) in methods) class_addMethod(cls, Sel(selector), implementation, types);
        objc_registerClassPair(cls);
        lock (classes) classes[name] = cls;
        return cls;
    }
    /// <summary>"c" for BOOL in type encodings on x64, "B" on arm64.</summary>
    internal static readonly string BoolType = RuntimeInformation.ProcessArchitecture == Architecture.X64 ? "c" : "B";

    // Blocks (the Blocks ABI): a heap block whose invoke function receives the block, with a GCHandle to its state behind the
    // standard fields. It starts with one reference, which the caller drops after handing it over; the runtime frees it and its
    // dispose helper frees the state when the last copy is released.
    [StructLayout(LayoutKind.Sequential)]
    private struct BlockLiteral { internal nint Isa; internal int Flags; internal int Reserved; internal nint Invoke; internal BlockDescriptor* Descriptor; internal nint State; }
    [StructLayout(LayoutKind.Sequential)]
    private struct BlockDescriptor { internal nuint Reserved, Size; internal nint Copy, Dispose; internal nint Signature; }
    private const int BlockNeedsFree = 1 << 24, BlockHasCopyDispose = 1 << 25, BlockHasSignature = 1 << 30;
    private static readonly nint mallocBlock = NativeLibrary.GetExport(system, "_NSConcreteMallocBlock");
    private static readonly Dictionary<string, nint> descriptors = new(StringComparer.Ordinal);
    /// <summary>A block calling <paramref name="invoke"/> (block first, then the block's arguments) with <paramref name="state"/>
    /// available through <see cref="BlockState"/>. Hand it to the API, then call <see cref="ReleaseBlock"/>.</summary>
    internal static nint Block(nint invoke, object state, string signature)
    {
        nint descriptor;
        lock (descriptors)
            if (!descriptors.TryGetValue(signature, out descriptor))
            {
                var d = (BlockDescriptor*)NativeMemory.AllocZeroed((nuint)sizeof(BlockDescriptor));
                d->Size = (nuint)sizeof(BlockLiteral);
                d->Copy = (nint)(delegate* unmanaged<nint, nint, void>)&BlockCopy;
                d->Dispose = (nint)(delegate* unmanaged<nint, void>)&BlockDispose;
                d->Signature = Marshal.StringToHGlobalAnsi(signature);
                descriptors[signature] = descriptor = (nint)d;
            }
        var block = (BlockLiteral*)NativeMemory.Alloc((nuint)sizeof(BlockLiteral)); // malloc: the runtime frees it
        block->Isa = mallocBlock;
        block->Flags = BlockNeedsFree | BlockHasCopyDispose | BlockHasSignature | 2; // one reference
        block->Reserved = 0;
        block->Invoke = invoke;
        block->Descriptor = (BlockDescriptor*)descriptor;
        block->State = GCHandle.ToIntPtr(GCHandle.Alloc(state));
        return (nint)block;
    }
    internal static T BlockState<T>(nint block) where T : class => (T)GCHandle.FromIntPtr(((BlockLiteral*)block)->State).Target!;
    internal static void ReleaseBlock(nint block) => _Block_release(block);
    [UnmanagedCallersOnly] private static void BlockCopy(nint destination, nint source) { }
    [UnmanagedCallersOnly]
    private static void BlockDispose(nint block)
    {
        var handle = GCHandle.FromIntPtr(((BlockLiteral*)block)->State);
        if (handle.IsAllocated) handle.Free();
    }
    /// <summary>Calls a block the system handed over, such as a decision or completion handler, with one argument.</summary>
    internal static void Invoke(nint block, nint argument) => ((delegate* unmanaged<nint, nint, void>)((BlockLiteral*)block)->Invoke)(block, argument);
}

[StructLayout(LayoutKind.Sequential)] internal struct CGPoint { internal double X, Y; }
[StructLayout(LayoutKind.Sequential)] internal struct CGSize { internal double Width, Height; }
[StructLayout(LayoutKind.Sequential)]
internal struct CGRect
{
    internal double X, Y, Width, Height;
    internal CGRect(double x, double y, double width, double height) { X = x; Y = y; Width = width; Height = height; }
}
[StructLayout(LayoutKind.Sequential)] internal struct NSRange { internal nuint Location, Length; }
