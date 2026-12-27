using HarmonyWin.Desktop;

internal static class AppleReceiveTests
{
    public static void Run()
    {
        static void Check(bool ok, string test)
        {
            if (!ok) throw new InvalidOperationException("Apple receive: " + test);
        }

        (string Test, string Json, bool Expected)[] openings =
        [
            ("compact", """{"PKG_NAME":"com.huawei.nearby","CODE":4}""", true),
            ("reordered and spaced", """
                {
                    "CODE": 4,
                    "PKG_NAME" : "com.huawei.nearby"
                }
                """, true),
            ("escaped JSON string", """{"PKG_NAME":"com.huawei.\u006eearby"}""", true),
            ("missing field", """{"CODE":4}""", false),
            ("different package", """{"PKG_NAME":"com.huawei.nearby.other"}""", false),
            ("case-sensitive value", """{"PKG_NAME":"com.huawei.Nearby"}""", false),
            ("case-sensitive key", """{"pkg_name":"com.huawei.nearby"}""", false),
            ("nested only", """{"data":{"PKG_NAME":"com.huawei.nearby"}}""", false),
            ("array root", """[{"PKG_NAME":"com.huawei.nearby"}]""", false),
            ("truncated", """{"PKG_NAME":"com.huawei.nearby" """, false),
            ("trailing garbage", """{"PKG_NAME":"com.huawei.nearby"}!""", false),
            ("empty", "", false),
            ("duplicate first match", """{"PKG_NAME":"com.huawei.nearby","PKG_NAME":"other"}""", false),
            ("duplicate last match", """{"PKG_NAME":"other","PKG_NAME":"com.huawei.nearby"}""", false),
            ("duplicate same value", """{"PKG_NAME":"com.huawei.nearby","PKG_NAME":"com.huawei.nearby"}""", false),
            ("null value", """{"PKG_NAME":null}""", false),
            ("number value", """{"PKG_NAME":4}""", false),
            ("boolean value", """{"PKG_NAME":true}""", false),
            ("array value", """{"PKG_NAME":["com.huawei.nearby"]}""", false),
            ("object value", """{"PKG_NAME":{"PKG_NAME":"com.huawei.nearby"}}""", false)
        ];
        foreach (var (test, json, expected) in openings)
            Check(AppleReceive.IsApple(json) == expected, test);
        Console.WriteLine($"PASS Apple opening JSON ({openings.Length} cases)");

        static void Silent((bool SendInfo, bool SendAck, ulong Seq) result, string test) =>
            Check(!result.SendInfo && !result.SendAck, test);

        Check(AppleReceive.IsOpening("""{"CODE" : 4}""") &&
              !AppleReceive.IsOpening("""{"CODE":40}""") &&
              !AppleReceive.IsOpening("""{"CODE":4,"CODE":4}"""), "parse exact opening code");
        var unknown = new AppleMetadataExchange();
        unknown.ObserveTag(1);
        unknown.ObserveTag(10);
        Check(!unknown.NeedsFallback, "out-of-order address cannot opt in");
        unknown.ObserveTag(4);
        unknown.ObserveTag(10);
        Check(unknown.NeedsFallback, "early command before network negotiation");
        unknown = new AppleMetadataExchange();
        unknown.ObserveTag(4);
        unknown.ObserveTag(10);
        Check(!unknown.NeedsFallback, "address exchange alone leaves Mate 60 unchanged");
        unknown.ObserveTag(1);
        Check(unknown.NeedsFallback, "unmarked approved sender stalled after address");
        unknown.Start(1);
        Check(!unknown.NeedsFallback, "fallback is one-shot");
        var normal = new AppleMetadataExchange();
        normal.ObserveTag(4);
        normal.ObserveTag(10);
        normal.ObserveChannel();
        normal.ObserveTag(1);
        Check(!normal.NeedsFallback, "no fallback once normal negotiation starts");
        Console.WriteLine("PASS iPhone 11 and Mate 60 control transitions");
        var localFirst = new AppleMetadataExchange();
        Check(localFirst.ShouldReplyToAddress() && !localFirst.ShouldReplyToAddress(),
            "bound symmetric logical address replies to one per session");
        Check(localFirst.Start(42) == (true, false, 42UL), "initial local exchange");
        Silent(localFirst.Start(42), "duplicate local start");
        Silent(localFirst.Start(99), "changed local sequence must not restart exchange");
        Check(localFirst.Reply(ulong.MaxValue) == (false, true, ulong.MaxValue), "preserve 64-bit peer sequence");
        Check(localFirst.Reply(0) == (false, true, 0UL), "acknowledge zero sequence");
        Silent(localFirst.Start(1), "no restart after peer response");

        var peerFirst = new AppleMetadataExchange();
        Check(peerFirst.Reply(77) == (true, true, 77UL), "peer initiates exchange in a fresh session");
        Silent(peerFirst.Start(123), "late local start");
        Check(peerFirst.Reply(77) == (false, true, 77UL), "acknowledge retransmission without repeating info");
        Check(peerFirst.Reply(78) == (false, true, 78UL), "acknowledge new sequence without repeating info");
        Silent(peerFirst.Start(124), "late local retry");
        Console.WriteLine("PASS Apple metadata exchange, both initiation orders and retries");
    }
}
