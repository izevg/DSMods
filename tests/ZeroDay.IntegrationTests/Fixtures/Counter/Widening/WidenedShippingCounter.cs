using DojinshiShop.ZeroDay.Domain.CounterGoodsLayout;

namespace DojinshiShop.ZeroDay.IntegrationTests;

internal static class WidenedShippingCounter
{
    // Full-precision bounds from the widened till. The geometry oracle includes two
    // duplicate collider/render entries that the production scene reader merges.
    private static readonly CounterPropObstacle[] Props =
    [
        new(
            "FX_RegisterCounter_CardTerminal_LOD0",
            0.0520000868f,
            0.14000009f,
            -0.2780226f,
            -0.113561809f,
            -0.003499966f,
            0.105500922f
        ),
        new(
            "FX_RegisterCounter_CardTerminal_LOD1",
            0.0520000868f,
            0.14000009f,
            -0.277989119f,
            -0.113621019f,
            -0.003499966f,
            0.105491385f
        ),
        new(
            "FX_RegisterCounter_Card_Screen",
            0.07000009f,
            0.122000076f,
            -0.176518112f,
            -0.1402658f,
            0.0722875f,
            0.08919221f
        ),
        new(
            "FX_RegisterCounter_CashTray_LOD0",
            0.2474999f,
            0.462499917f,
            -0.265000045f,
            -0.115000032f,
            -0.00349991024f,
            0.01650016f
        ),
        new(
            "FX_RegisterCounter_CashTray_LOD1",
            0.247568175f,
            0.46242708f,
            -0.26502496f,
            -0.11497511f,
            -0.00350283086f,
            0.0165045112f
        ),
        new(
            "FX_RegisterCounter_Keyboard_LOD0",
            -0.764212549f,
            -0.395787537f,
            0.08496828f,
            0.232530832f,
            -0.00339998771f,
            0.0247734971f
        ),
        new(
            "FX_RegisterCounter_Keyboard_LOD1",
            -0.7640625f,
            -0.395946175f,
            0.08496841f,
            0.232372373f,
            -0.0034704404f,
            0.024764318f
        ),
        new(
            "FX_RegisterCounter_Keycaps",
            -0.7555925f,
            -0.404407561f,
            0.106088169f,
            0.223910749f,
            0.01136784f,
            0.0273108073f
        ),
        new(
            "FX_RegisterCounter_Monitor_LOD0",
            -0.825000048f,
            -0.335000038f,
            -0.1925002f,
            -0.0275001377f,
            -0.00339990854f,
            0.39650017f
        ),
        new(
            "FX_RegisterCounter_Monitor_LOD1",
            -0.8247123f,
            -0.3352878f,
            -0.1921739f,
            -0.0278264433f,
            -0.00339996815f,
            0.3962301f
        ),
        new(
            "FX_RegisterCounter_Mouse_LOD0",
            -0.390000075f,
            -0.210000068f,
            0.07999971f,
            0.229999721f,
            -0.00349994f,
            0.0346326381f
        ),
        new(
            "FX_RegisterCounter_Mouse_LOD1",
            -0.390000075f,
            -0.210000068f,
            0.07999971f,
            0.229999721f,
            -0.00343264639f,
            0.0344330221f
        ),
        new(
            "FX_RegisterCounter_POS_LOD0",
            -0.3874998f,
            -0.0519997925f,
            -0.050000526f,
            0.174999535f,
            -0.00349998474f,
            0.388021f
        ),
        new(
            "FX_RegisterCounter_POS_LOD1",
            -0.3874817f,
            -0.05197312f,
            -0.05012367f,
            0.17480129f,
            -0.00349998474f,
            0.3877325f
        ),
        new(
            "FX_RegisterCounter_POS_Screen",
            -0.371999919f,
            -0.0679999f,
            0.0583731048f,
            0.154730156f,
            0.0740769953f,
            0.2807151f
        ),
        new(
            "FX_RegisterCounter_POS_VFD",
            -0.3059999f,
            -0.133999914f,
            -0.03878373f,
            -0.0332168043f,
            0.32869482f,
            0.368305445f
        ),
        new(
            "FX_RegisterCounter_Printer_LOD0",
            0.7845f,
            0.925500035f,
            -0.0437218919f,
            0.12392696f,
            -0.00350002944f,
            0.140342519f
        ),
        new(
            "FX_RegisterCounter_Printer_LOD1",
            0.784499347f,
            0.925500453f,
            -0.0437215567f,
            0.123846516f,
            -0.00350002944f,
            0.140352532f
        ),
        new(
            "FX_RegisterCounter_Rack_LOD0",
            0.488599956f,
            0.7914f,
            -0.2110202f,
            -0.05000037f,
            -0.00339990854f,
            0.5585001f
        ),
        new(
            "FX_RegisterCounter_Rack_LOD0",
            0.488599956f,
            0.7914f,
            -0.2110202f,
            -0.05000037f,
            -0.00339990854f,
            0.5585001f
        ),
        new(
            "FX_RegisterCounter_Rack_LOD1",
            0.4886311f,
            0.791368842f,
            -0.2110202f,
            -0.05000037f,
            -0.00339996815f,
            0.5585226f
        ),
        new(
            "FX_RegisterCounter_RackNotes",
            0.515f,
            0.765f,
            -0.0512003526f,
            -0.03430029f,
            0.13150017f,
            0.5245002f
        ),
        new(
            "FX_RegisterCounter_Scanner",
            0.04823415f,
            0.111765683f,
            0.07133542f,
            0.181003943f,
            0.01532384f,
            0.1697965f
        ),
        new(
            "FX_RegisterCounter_Scanner",
            0.04823415f,
            0.111765683f,
            0.07133542f,
            0.181003943f,
            0.01532384f,
            0.1697965f
        ),
        new(
            "FX_RegisterCounter_ScannerStand_LOD0",
            0.0278000273f,
            0.132200047f,
            0.0627997741f,
            0.16719979f,
            -0.00349990465f,
            0.0566238537f
        ),
        new(
            "FX_RegisterCounter_ScannerStand_LOD1",
            0.0278256722f,
            0.132174641f,
            0.0628203452f,
            0.167163953f,
            -0.00349996425f,
            0.0566613451f
        ),
        new(
            "FX_RegisterCounter_SneezeGuard",
            -0.3000001f,
            0.199999958f,
            -0.0600005351f,
            0.059999574f,
            -0.00349992514f,
            0.651500165f
        ),
        new(
            "cab_card",
            0.0876430944f,
            0.106440835f,
            -0.118641518f,
            0.0222555771f,
            -0.012107322f,
            0.009406278f
        ),
        new(
            "cab_kb",
            -0.7609365f,
            -0.5781045f,
            -0.109354034f,
            0.08588594f,
            -0.009419339f,
            0.00635351427f
        ),
        new(
            "cab_mon0",
            -0.749609947f,
            -0.5824783f,
            -0.208356351f,
            -0.07300054f,
            -0.009904847f,
            0.102976784f
        ),
        new(
            "cab_mon1",
            -0.760405838f,
            -0.5718922f,
            -0.215381384f,
            -0.07360015f,
            -0.009647772f,
            0.101174518f
        ),
        new(
            "cab_mouse",
            -0.748695731f,
            -0.29729116f,
            -0.109231271f,
            0.09147189f,
            -0.00933908951f,
            0.009778733f
        ),
        new(
            "cab_pos0",
            -0.1222027f,
            -0.03680318f,
            0.0281664543f,
            0.07389958f,
            -0.012205964f,
            0.0103892144f
        ),
        new(
            "cab_pos1",
            -0.122201353f,
            -0.0367887951f,
            0.0208877921f,
            0.05789905f,
            -0.0121520208f,
            0.0103893923f
        ),
        new(
            "cab_prn0",
            0.7556816f,
            0.824361265f,
            -0.0436990075f,
            -0.0136510571f,
            -0.0118492581f,
            0.0102439858f
        ),
        new(
            "cab_prn1",
            0.755648f,
            0.836240649f,
            -0.043566823f,
            -0.008126048f,
            -0.0118711339f,
            0.01035503f
        ),
        new(
            "cab_scan_a",
            0.075047195f,
            0.0816407651f,
            0.1761288f,
            0.197386324f,
            0.00179344229f,
            0.0199531931f
        ),
        new(
            "cab_scan_b",
            -0.106607512f,
            -0.0756127238f,
            0.133457825f,
            0.174296692f,
            0.000101563055f,
            0.0121035613f
        ),
        new(
            "cab_scan_coil",
            -0.07806428f,
            0.07763295f,
            0.172370866f,
            0.22139363f,
            -0.0033999458f,
            0.009800054f
        ),
        new(
            "cab_scan_plug",
            -0.11939998f,
            -0.105799973f,
            0.129999757f,
            0.139999747f,
            0.00550007727f,
            0.01550007f
        ),
        new(
            "tape_mon",
            -0.7731999f,
            -0.468861461f,
            -0.242152989f,
            0.0230395719f,
            -0.00329994643f,
            0.006250138f
        ),
        new(
            "RegisterBagStand/DR_BagBlack_Stack",
            0.6208227f,
            0.8185012f,
            0.158042222f,
            0.300755322f,
            0.000499924645f,
            0.0571859255f
        ),
    ];

    internal static CounterSurface Surface(
        (float X, float Y)? goodsAnchor = null,
        (float X, float Y)? baggingAnchor = null
    ) =>
        new(
            new CounterZoneBounds(-0.973760068f, 0.973760068f, -0.309708744f, 0.2897078f),
            Props,
            goodsAnchor: goodsAnchor,
            baggingAnchor: baggingAnchor
        );

    internal static CounterSurface V011Surface(
        bool includeSneezeGuard = true,
        (float X, float Y)? goodsAnchor = null,
        (float X, float Y)? baggingAnchor = null,
        CounterPropObstacle[]? extraObstacles = null
    )
    {
        var obstacles = new System.Collections.Generic.List<CounterPropObstacle>(
            Props.Length + (extraObstacles?.Length ?? 0)
        );
        foreach (CounterPropObstacle prop in Props)
        {
            if (
                !includeSneezeGuard
                && prop.Name.Contains("SneezeGuard", System.StringComparison.Ordinal)
            )
            {
                continue;
            }

            float deltaRight = DeltaFromV010InRegisterRight(prop.Name);
            obstacles.Add(
                new CounterPropObstacle(
                    prop.Name,
                    prop.MinX + deltaRight,
                    prop.MaxX + deltaRight,
                    prop.MinY,
                    prop.MaxY,
                    prop.MinUp,
                    prop.MaxUp
                )
            );
        }

        if (extraObstacles is not null)
        {
            obstacles.AddRange(extraObstacles);
        }

        return new CounterSurface(
            new CounterZoneBounds(-0.98010821f, 0.98010821f, -0.309708744f, 0.2897078f),
            obstacles,
            goodsAnchor: goodsAnchor,
            baggingAnchor: baggingAnchor
        );
    }

    private static float DeltaFromV010InRegisterRight(string name)
    {
        // In Register.Right coordinates (+X = printer/rack, -X = PC/POS):
        // v0.1.0 had Printer at +0.120 and POS/Scanner at -0.120; v0.1.1 places
        // Rack & Printer at +0.160 and PC/CardTerminal/POS/Scanner at -0.145.
        if (name.Contains("Rack", System.StringComparison.Ordinal))
        {
            return 0.160f;
        }

        if (name.Contains("RegisterBagStand", System.StringComparison.Ordinal))
        {
            return RegisterTabletopProfile.BagStandShiftMeters;
        }

        if (
            name.Contains("Printer", System.StringComparison.Ordinal)
            || name.StartsWith("cab_prn", System.StringComparison.Ordinal)
        )
        {
            return 0.040f;
        }

        if (
            name.Contains("Monitor", System.StringComparison.Ordinal)
            || name.Contains("Keyboard", System.StringComparison.Ordinal)
            || name.Contains("Keycaps", System.StringComparison.Ordinal)
            || name.Contains("Mouse", System.StringComparison.Ordinal)
            || name.Contains("CardTerminal", System.StringComparison.Ordinal)
            || name.Contains("Card_Screen", System.StringComparison.Ordinal)
            || name.StartsWith("cab_kb", System.StringComparison.Ordinal)
            || name.StartsWith("cab_mon", System.StringComparison.Ordinal)
            || name.StartsWith("cab_mouse", System.StringComparison.Ordinal)
            || name.StartsWith("cab_card", System.StringComparison.Ordinal)
            || string.Equals(name, "tape_mon", System.StringComparison.Ordinal)
        )
        {
            return -0.145f;
        }

        if (
            name.Contains("POS", System.StringComparison.Ordinal)
            || name.Contains("Scanner", System.StringComparison.Ordinal)
            || name.StartsWith("cab_pos", System.StringComparison.Ordinal)
            || name.StartsWith("cab_scan", System.StringComparison.Ordinal)
        )
        {
            return -0.025f;
        }

        return 0f;
    }

    internal static CounterItemSpec[] MixedBasket() =>
        [
            new(0, CounterItemKind.UprightBox, 0.220000118f, 0.180000186f, 0.320000142f), // Figure
            new(1, CounterItemKind.UprightBox, 0.290000081f, 0.0540001169f, 0.408000052f), // DakimakuraPack
            new(2, CounterItemKind.UprightBox, 0.211964518f, 0.06293434f, 0.301964551f), // Game
            new(3, CounterItemKind.FlatStackable, 0.12976107f, 0.18395865f, 0.0193135235f), // Manga
            new(4, CounterItemKind.FlatStackable, 0.129761547f, 0.183961138f, 0.0202071089f), // Manga
            new(5, CounterItemKind.FlatBase, 0.182740077f, 0.257000178f, 0.00400005933f), // Doujin
            new(6, CounterItemKind.FlatBase, 0.184366718f, 0.258956641f, 0.009787425f), // Doujin
            CounterItemSpec.RolledTapestry(7),
        ];
}
