namespace BoardGame.Games.JiJiKill;

public static class JiJiKillCatalog
{
    public const int StandardDeckSize = 108;
    public const int MinIdentityPlayers = 4;
    public const int MaxIdentityPlayers = 8;

    public static IReadOnlyList<CharacterDefinition> Characters { get; } =
    [
        Character("yishen", "亿神", "男", "摸牌爆发", 4, "狂胶：满绩点也可使用胶丸，绩点上限+1并回复1点"),
        Character("binbin", "彬彬", "男", "辅助", 3, "帮忙：限一次，至多两名角色各摸1张", "认真：每轮结束可回复1点绩点"),
        Character("laoma", "老马", "男", "强攻", 4, "免修：点名无次数限制，命中后摸2张", "健身：计算与别人距离-1"),
        Character("yunyun", "云云", "男", "肉盾", 6, "忧郁：红色点名无效；黑色点名需两张签到"),
        Character("laohou", "老侯", "男", "蹭牌", 3, "骚气：使用知识牌后摸1张或本回合手牌上限+1", "喜美：视为装备黑丝"),
        Character("baobao", "鲍鲍", "男", "反制", 4, "玩粥：成为上课目标时可弃牌转移目标"),
        Character("mimi", "咪咪", "男", "后期", 4, "胃袋：每次令别人损失绩点后摸1张"),
        Character("tutu", "涂涂", "男", "发育", 4, "打胶：限一次，红牌当胶丸或黑牌当点名"),
        Character("laozhuo", "老卓", "男", "摸牌", 3, "炉石：限一次，摸绩点上限张再弃等量牌", "熬夜：回合结束无手牌时摸2张"),
        Character("xiaomei", "小美", "女", "辅助", 3, "送温暖：限一次，弃1牌令一人摸2张或回复1点"),
        Character("daxiong", "大熊", "男", "防御", 4, "皮厚：点名造成的绩点损失始终为1", "夜宵：回合未损失绩点则摸1张"),
        Character("aqiang", "阿强", "男", "强攻", 4, "连招：点名命中后限一次弃1牌，目标再损失1点"),
        Character("pingge", "平哥", "男", "苟活", 3, "躺平：少摸1张，本回合不能成为点名目标"),
        Character("dage", "达哥", "男", "干扰", 3, "传纸条：限一次，与一名角色各展示并交换一张手牌"),
        Character("laoban", "老班", "男", "反制", 4, "查岗：限一次，令一人展示手牌，黑色则弃置"),
        Character("xueba", "学霸", "女", "爆发", 3, "刷题：点名时弃1张黑牌，令其不可被签到响应"),
        Character("citou", "刺头", "男", "卖血", 4, "顶嘴：损失绩点后摸1张"),
        Character("baoan", "保安", "男", "控制", 3, "锁门：限一次，弃1牌令一人跳过下次出牌阶段")
    ];

    public static IReadOnlyDictionary<string, CharacterDefinition> CharacterById { get; } =
        Characters.ToDictionary(character => character.Id, StringComparer.Ordinal);

    public static IReadOnlyList<SchoolRole> RolesForPlayerCount(int playerCount) => playerCount switch
    {
        4 => [SchoolRole.Principal, SchoolRole.Monitor, SchoolRole.Truant, SchoolRole.Grinder],
        5 => [SchoolRole.Principal, SchoolRole.Monitor, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Grinder],
        6 => [SchoolRole.Principal, SchoolRole.Monitor, SchoolRole.Monitor, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Grinder],
        7 => [SchoolRole.Principal, SchoolRole.Monitor, SchoolRole.Monitor, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Grinder],
        8 => [SchoolRole.Principal, SchoolRole.Monitor, SchoolRole.Monitor, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Truant, SchoolRole.Grinder],
        _ => throw new ArgumentOutOfRangeException(nameof(playerCount), "身份局仅支持4至8人。")
    };

    public static List<SchoolCard> CreateStandardDeck()
    {
        var cards = new List<SchoolCard>(StandardDeckSize);
        var sequence = 0;
        var rank = 1;

        void Add(
            SchoolCardKind kind,
            string name,
            SchoolSuit suit,
            SchoolCardCategory category,
            string description,
            EquipmentSlot? slot = null,
            int attackRange = 1)
        {
            cards.Add(new SchoolCard(
                $"school-{sequence++:000}",
                kind,
                name,
                suit,
                rank,
                category,
                description,
                slot,
                attackRange));
            rank = rank == 13 ? 1 : rank + 1;
        }

        var red = new[] { SchoolSuit.Hearts, SchoolSuit.Diamonds };
        var black = new[] { SchoolSuit.Spades, SchoolSuit.Clubs };
        var mixed = new[] { SchoolSuit.Hearts, SchoolSuit.Spades, SchoolSuit.Diamonds, SchoolSuit.Clubs };

        for (var index = 0; index < 30; index++)
        {
            var suit = index < 9 ? red[index % red.Length] : black[index % black.Length];
            Add(SchoolCardKind.RollCall, "点名", suit, SchoolCardCategory.Basic, "目标打出签到，否则损失1点绩点。");
        }
        for (var index = 0; index < 15; index++)
            Add(SchoolCardKind.Attendance, "签到", red[index % red.Length], SchoolCardCategory.Basic, "抵消点名，或响应上课与群体检查。");
        for (var index = 0; index < 8; index++)
            Add(SchoolCardKind.Capsule, "胶丸", red[index % red.Length], SchoolCardCategory.Basic, "回复1点绩点，或救援挂科边缘的角色。");

        AddMany(SchoolCardKind.Scholarship, "奖学金", 4, SchoolCardCategory.Knowledge, "摸2张牌。", mixed, Add);
        AddMany(SchoolCardKind.SurpriseInspection, "突击检查", 6, SchoolCardCategory.Knowledge, "令目标弃置1张手牌或装备。", mixed, Add);
        AddMany(SchoolCardKind.OpenBookExam, "开卷考", 2, SchoolCardCategory.Knowledge, "亮出与存活角色数相同的牌，依次各选1张。", mixed, Add);
        AddMany(SchoolCardKind.MidtermExam, "期中考试", 3, SchoolCardCategory.Knowledge, "其他角色打出签到，否则损失1点绩点。", mixed, Add);
        AddMany(SchoolCardKind.Class, "上课", 3, SchoolCardCategory.Knowledge, "双方轮流打出签到，先放弃者损失1点绩点。", mixed, Add);
        AddMany(SchoolCardKind.BroadcastExercise, "广播操检查", 1, SchoolCardCategory.Knowledge, "目标及其攻击范围内角色打出签到，否则损失1点绩点。", mixed, Add);

        AddMany(SchoolCardKind.EarlyClass, "早八签到", 3, SchoolCardCategory.DelayedKnowledge, "黑色判定时跳过出牌阶段。", mixed, Add);
        AddMany(SchoolCardKind.FinalExam, "期末考试", 2, SchoolCardCategory.DelayedKnowledge, "黑桃判定时损失3点绩点，否则传给下家。", [SchoolSuit.Spades], Add);
        AddMany(SchoolCardKind.FailureWarning, "挂科预警", 2, SchoolCardCategory.DelayedKnowledge, "非红桃判定时弃2张牌。", mixed, Add);
        AddMany(SchoolCardKind.Homework, "布置作业", 2, SchoolCardCategory.DelayedKnowledge, "红色判定可弃1牌完成，否则损失1点绩点并保留。", mixed, Add);

        AddEquipment(SchoolCardKind.OrdinaryDormitory, "普通宿舍", EquipmentSlot.Dormitory, 1, "基础攻击范围1。", SchoolSuit.Clubs, Add);
        AddEquipment(SchoolCardKind.BunkBedDesk, "上床下桌", EquipmentSlot.Dormitory, 2, "攻击范围2。", SchoolSuit.Hearts, Add);
        AddEquipment(SchoolCardKind.ClothesPole, "长杆晾衣架", EquipmentSlot.Dormitory, 2, "点名被抵消后可追刀。", SchoolSuit.Spades, Add);
        AddEquipment(SchoolCardKind.StudyDesk, "卷王书桌", EquipmentSlot.Dormitory, 1, "每回合可使用任意张点名。", SchoolSuit.Clubs, Add);
        AddEquipment(SchoolCardKind.FoldingChair, "折叠椅", EquipmentSlot.Dormitory, 3, "点名被抵消时可弃2牌强制命中。", SchoolSuit.Diamonds, Add);
        AddEquipment(SchoolCardKind.Balcony, "阳台", EquipmentSlot.Dormitory, 3, "点名可额外指定至多两名目标。", SchoolSuit.Spades, Add);

        AddEquipment(SchoolCardKind.OxfordDictionary, "牛津词典", EquipmentSlot.Book, 1, "点名无视衣服区效果。", SchoolSuit.Clubs, Add);
        AddEquipment(SchoolCardKind.ExamWorkbook, "五年高考", EquipmentSlot.Book, 1, "点名空手目标时绩点损失+1。", SchoolSuit.Spades, Add);
        AddEquipment(SchoolCardKind.CheatSheet, "小抄", EquipmentSlot.Book, 1, "点名唯一目标后令其弃牌或让你摸牌。", SchoolSuit.Hearts, Add);
        AddEquipment(SchoolCardKind.MistakeNotebook, "错题本", EquipmentSlot.Book, 1, "点名造成绩点损失后摸1张。", SchoolSuit.Diamonds, Add);
        AddEquipment(SchoolCardKind.StudentUnionCard, "学生会工作证", EquipmentSlot.Book, 1, "点名命中后可弃目标一件装备。", SchoolSuit.Clubs, Add);

        AddEquipment(SchoolCardKind.AirConditionedClassroom, "空调教室", EquipmentSlot.TeachingBuilding, 1, "需要签到时红色判定视为签到。", SchoolSuit.Hearts, Add);
        AddEquipment(SchoolCardKind.AccessControl, "门禁系统", EquipmentSlot.TeachingBuilding, 1, "黑色点名对你无效。", SchoolSuit.Clubs, Add);
        AddEquipment(SchoolCardKind.MosquitoNet, "蚊帐", EquipmentSlot.TeachingBuilding, 1, "免疫群体检查，但点名损失+1。", SchoolSuit.Spades, Add);
        AddEquipment(SchoolCardKind.ConvenienceStore, "小卖部", EquipmentSlot.TeachingBuilding, 1, "单次绩点损失至多1，失去时回复1点。", SchoolSuit.Diamonds, Add);

        AddEquipment(SchoolCardKind.SchoolUniform, "校服", EquipmentSlot.Clothing, 1, "挂科边缘时可弃装备回复1点。", SchoolSuit.Hearts, Add);
        AddEquipment(SchoolCardKind.DownJacket, "羽绒服", EquipmentSlot.Clothing, 1, "期末考试与点名造成的绩点损失-1。", SchoolSuit.Diamonds, Add);
        AddEquipment(SchoolCardKind.BlackStockings, "黑丝", EquipmentSlot.Clothing, 1, "被点名命中时来源弃1张手牌。", SchoolSuit.Clubs, Add);
        AddEquipment(SchoolCardKind.Pajamas, "睡衣", EquipmentSlot.Clothing, 1, "回合未损失绩点则结束时回复1点。", SchoolSuit.Hearts, Add);

        AddEquipment(SchoolCardKind.Bicycle, "自行车", EquipmentSlot.Transport, 1, "其他角色计算与你距离+1。", SchoolSuit.Clubs, Add);
        AddEquipment(SchoolCardKind.ElectricBike, "电动车", EquipmentSlot.Transport, 1, "你计算与其他角色距离-1。", SchoolSuit.Diamonds, Add);
        AddEquipment(SchoolCardKind.SchoolBus, "校车", EquipmentSlot.Transport, 1, "距离-1；可暂存至多2张手牌。", SchoolSuit.Hearts, Add);
        AddEquipment(SchoolCardKind.PrivateCar, "私家车", EquipmentSlot.Transport, 1, "别人到你距离+1，你到别人距离-1。", SchoolSuit.Spades, Add);

        Add(SchoolCardKind.CafeteriaBonus, "食堂阿姨手不抖", SchoolSuit.Hearts, SchoolCardCategory.Event, "所有角色回复1点绩点。");
        Add(SchoolCardKind.PowerOutage, "临时停电", SchoolSuit.Spades, SchoolCardCategory.Event, "所有角色弃1张手牌。");
        Add(SchoolCardKind.ClubRecruitment, "社团招新", SchoolSuit.Diamonds, SchoolCardCategory.Event, "所有角色各摸1张牌。");
        Add(SchoolCardKind.PrincipalInspection, "校长巡视", SchoolSuit.Clubs, SchoolCardCategory.Event, "本回合全场签到无效。");

        if (cards.Count != StandardDeckSize)
            throw new InvalidOperationException($"标准牌堆应为{StandardDeckSize}张，实际为{cards.Count}张。");
        return cards;
    }

    private static CharacterDefinition Character(
        string id,
        string name,
        string gender,
        string archetype,
        int initialGpa,
        params string[] skills) =>
        new(id, name, gender, archetype, initialGpa, skills);

    private static void AddMany(
        SchoolCardKind kind,
        string name,
        int count,
        SchoolCardCategory category,
        string description,
        IReadOnlyList<SchoolSuit> suits,
        Action<SchoolCardKind, string, SchoolSuit, SchoolCardCategory, string, EquipmentSlot?, int> add)
    {
        for (var index = 0; index < count; index++)
            add(kind, name, suits[index % suits.Count], category, description, null, 1);
    }

    private static void AddEquipment(
        SchoolCardKind kind,
        string name,
        EquipmentSlot slot,
        int attackRange,
        string description,
        SchoolSuit suit,
        Action<SchoolCardKind, string, SchoolSuit, SchoolCardCategory, string, EquipmentSlot?, int> add) =>
        add(kind, name, suit, SchoolCardCategory.Equipment, description, slot, attackRange);
}
