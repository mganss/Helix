using System.Buffers.Binary;
using Helix;
using Helix.Interop;

// Toast XML, argument encoding, identities, the icon PNG and the headless session's notifications. No toast is shown.
internal static class NotificationChecks
{
    internal static void Run(Action<bool, string> check)
    {
        check(new WindowOptions().NotificationLaunchArgument == "-ToastActivated" && new WindowOptions { NotificationLaunchArgument = "--toast-activated" }.NotificationLaunchArgument == "--toast-activated",
            "The notification launch argument defaults to -ToastActivated and can be replaced.");
        foreach (var bad in new[] { "", "two words", "\"quoted\"", "tab	here" })
        {
            var threw = false;
            try { _ = new WindowOptions { NotificationLaunchArgument = bad }; } catch (ArgumentException) { threw = true; }
            check(threw, $"'{bad}' is refused as a notification launch argument: it must stay one argument.");
        }
        var full = new Notification("Updates available", "3 programs can be updated")
        {
            Tag = "updates", Arguments = "show-updates", Image = @"C:\Images\app logo.png",
            Buttons = [new("update-all", "Update all"), new("later", "Later")],
            Input = new("reply", "Type a reply"),
            Progress = new(0.4, "Downloading") { Title = "Helix", ValueText = "2 of 5" },
            Silent = true, ExpiresAfter = TimeSpan.FromHours(4),
        };
        check(ToastXml.Build(full) ==
            "<toast launch=\"a=show-updates\"><visual><binding template=\"ToastGeneric\"><text>Updates available</text><text>3 programs can be updated</text>"
            + "<image placement=\"appLogoOverride\" src=\"file:///C:/Images/app%20logo.png\"/>"
            + "<progress title=\"{progressTitle}\" value=\"{progressValue}\" valueStringOverride=\"{progressValueString}\" status=\"{progressStatus}\"/></binding></visual>"
            + "<actions><input id=\"reply\" type=\"text\" placeHolderContent=\"Type a reply\"/>"
            + "<action content=\"Update all\" arguments=\"b=update-all&amp;a=show-updates\" activationType=\"foreground\"/>"
            + "<action content=\"Later\" arguments=\"b=later&amp;a=show-updates\" activationType=\"foreground\"/></actions><audio silent=\"true\"/></toast>",
            "Every notification option must reach the toast XML.");
        check(ToastXml.Build(new("T", "x")) == "<toast launch=\"a=\"><visual><binding template=\"ToastGeneric\"><text>T</text><text>x</text></binding></visual></toast>",
            "A plain notification must have only its texts.");
        check(ToastXml.Build(new("T", "x") { Progress = new(null, "Waiting") }).Contains("<progress value=\"{progressValue}\" status=\"{progressStatus}\"/>"),
            "Optional progress lines must be left out when not set.");
        check(ToastXml.Build(new("a<b>&\"c'\u0001\uD800z\U0001F600", "line\nbreak") { Arguments = "x&y=1 %" }) ==
            "<toast launch=\"a=x%26y%3D1%20%25\"><visual><binding template=\"ToastGeneric\"><text>a&lt;b&gt;&amp;&quot;c&apos;z\U0001F600</text><text>line\nbreak</text></binding></visual></toast>",
            "Markup characters must be escaped, and characters XML cannot hold dropped.");
        check(ToastXml.Build(new("T", "x") { Buttons = [new("a&b", "<B>")] }).Contains("<action content=\"&lt;B&gt;\" arguments=\"b=a%26b&amp;a=\""),
            "Button texts and ids must be escaped.");

        foreach (var (arguments, button) in new[] { ("", (string?)null), ("x&y=1 %", "b&c="), ("über/?#", "später"), ("a=b", null) })
            check(ToastXml.DecodeArguments(ToastXml.EncodeArguments(arguments, button)) == (arguments, button), $"Arguments '{arguments}' and button '{button}' must round-trip.");
        check(ToastXml.DecodeArguments("legacy") == ("legacy", null) && ToastXml.DecodeArguments("a=x&c=y") == ("a=x&c=y", null) && ToastXml.DecodeArguments("") == ("", null),
            "Arguments Helix did not encode must arrive whole.");

        foreach (var (bad, what) in new (Notification, string)[]
        {
            (new("T", "x") { Buttons = [.. Enumerable.Range(0, 6).Select(i => new NotificationButton("b" + i, "B"))] }, "six buttons"),
            (new("T", "x") { Tag = new string('t', 65) }, "a 65-character tag"),
            (new("T", "x") { Tag = "" }, "an empty tag"),
            (new("T", "x") { Progress = new(1.5, "s") }, "progress above 1"),
            (new("T", "x") { ExpiresAfter = TimeSpan.Zero }, "no expiry time"),
            (new("T", "x") { Buttons = [new("", "B")] }, "a button without an id"),
        })
        {
            try { ToastXml.Build(bad); check(false, $"A notification with {what} must be rejected."); }
            catch (ArgumentException) { check(true, ""); }
        }
        check(ToastXml.ProgressValues(new(0.4, "s")).First() == ("progressValue", "0.4") && ToastXml.ProgressValues(new(null, "s")).First() == ("progressValue", "indeterminate"),
            "Progress values must be invariant numbers, or indeterminate.");

        check(ToastNative.ModelId("My App") == "MyApp" && ToastNative.ModelId("a:b") == "a_b", "App user model IDs must have no spaces or invalid characters.");
        var clsid = ToastNative.Clsid("Helix.WindowTests");
        var bytes = clsid.ToByteArray();
        check(clsid == ToastNative.Clsid("helix.windowtests") && clsid != ToastNative.Clsid("Helix.Other") && bytes[7] >> 4 == 8 && bytes[8] >> 6 == 2,
            "The activator CLSID must be stable per app, case-insensitive, and a version 8 UUID.");
        check(clsid.ToString("D")[14] == '8', "The version digit must show in the CLSID's text.");

        // The PNG: valid chunk CRCs, and the stored deflate blocks hold the RGBA rows. 140 x 120 needs two blocks.
        check(ToastNative.Crc(~0u, "IEND"u8) == ~0xAE426082u, "CRC-32 must match PNG's.");
        var (width, height) = (140, 120);
        var pixels = Enumerable.Range(0, width * height).Select(i => (uint)i * 2654435761u).ToArray();
        var png = ToastNative.Png(width, height, pixels);
        check(png.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }), "A PNG starts with its signature.");
        var chunks = new List<(string Type, byte[] Data)>();
        for (var at = 8; at < png.Length;)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(png.AsSpan(at));
            var type = png.AsSpan(at + 4, 4);
            var data = png.AsSpan(at + 8, length);
            check(BinaryPrimitives.ReadUInt32BigEndian(png.AsSpan(at + 8 + length)) == ~ToastNative.Crc(ToastNative.Crc(~0u, type), data), "Each PNG chunk's CRC must match.");
            chunks.Add((System.Text.Encoding.ASCII.GetString(type), data.ToArray()));
            at += 12 + length;
        }
        check(string.Join(",", chunks.Select(c => c.Type)) == "IHDR,IDAT,IEND" && BinaryPrimitives.ReadInt32BigEndian(chunks[0].Data) == width
            && BinaryPrimitives.ReadInt32BigEndian(chunks[0].Data.AsSpan(4)) == height && chunks[0].Data[8] == 8 && chunks[0].Data[9] == 6, "The PNG header must describe 8-bit RGBA.");
        var zlib = chunks[1].Data;
        var raw = new List<byte>();
        var blocks = 0;
        for (var at = 2; ; blocks++)
        {
            var final = zlib[at] == 1;
            var size = zlib[at + 1] | zlib[at + 2] << 8;
            check((zlib[at + 3] | zlib[at + 4] << 8) == (~size & 0xFFFF), "Stored blocks carry their length's complement.");
            raw.AddRange(zlib.AsSpan(at + 5, size).ToArray());
            at += 5 + size;
            if (final) { blocks++; check(at + 4 == zlib.Length, "The Adler-32 checksum ends the stream."); break; }
        }
        var expected = new List<byte>();
        for (var y = 0; y < height; y++)
        {
            expected.Add(0);
            for (var x = 0; x < width; x++) { var p = pixels[y * width + x]; expected.AddRange([(byte)(p >> 16), (byte)(p >> 8), (byte)p, (byte)(p >> 24)]); }
        }
        uint a = 1, b = 0;
        foreach (var value in expected) { a = (a + value) % 65521; b = (b + a) % 65521; }
        check(zlib[0] == 0x78 && zlib[1] == 0x01 && blocks == 2 && raw.SequenceEqual(expected) && BinaryPrimitives.ReadUInt32BigEndian(zlib.AsSpan(zlib.Length - 4)) == (b << 16 | a),
            "The PNG data must be the RGBA rows, each after a zero filter byte, with their Adler-32.");

        // The test session records notifications and raises clicks with a render after them.
        var clicks = new List<NotificationActivatedEventArgs>();
        var window = new DesktopWindow(new WindowOptions(), () => Task.FromResult($"<p>{clicks.Count}:{clicks.LastOrDefault()?.ButtonId}:{clicks.LastOrDefault()?.Input.GetValueOrDefault("reply")}</p>"));
        window.NotificationActivated += clicks.Add;
        window.On("notify", _ => window.ShowNotification(full));
        var session = Helix.Testing.HelixTestSession.Start(window);
        session.Invoke("notify");
        window.ShowNotification(new("Other", "x"));
        window.ShowNotification(full with { Text = "replaced" });
        check(session.Notifications.Count == 2 && session.Notifications[1].Text == "replaced" && session.Notifications[0].Title == "Other", "A tag replaces the earlier notification.");
        check(window.UpdateNotification("updates", new(0.9, "Almost")) && session.Notifications[1].Progress?.Value == 0.9 && !window.UpdateNotification("gone", new(0.1, "s")),
            "UpdateNotification changes the recorded progress, and reports a missing tag.");
        session.ActivateNotification(session.Notifications[1], "update-all", new Dictionary<string, string> { ["reply"] = "hi" });
        check(clicks.Count == 1 && clicks[0] is { Arguments: "show-updates", ButtonId: "update-all" } && clicks[0].Input["reply"] == "hi" && session.Html == "<p>1:update-all:hi</p>",
            "A click reaches NotificationActivated with arguments, button and input, and the page renders after it.");
        try { session.ActivateNotification(full, "missing"); check(false, "A click on a missing button must be rejected."); }
        catch (ArgumentException) { check(true, ""); }
        window.RemoveNotification("updates");
        check(session.Notifications.Count == 1, "RemoveNotification removes by tag.");
        window.ClearNotifications();
        check(session.Notifications.Count == 0 && session.Errors.Count == 0, "ClearNotifications removes all.");
    }
}
