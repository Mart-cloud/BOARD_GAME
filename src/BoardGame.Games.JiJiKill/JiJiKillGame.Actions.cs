namespace BoardGame.Games.JiJiKill;

public sealed partial class JiJiKillGame
{
    public SchoolActionResult PlayCard(
        string playerId,
        string cardId,
        IReadOnlyList<string>? targetPlayerIds = null,
        IReadOnlyList<string>? paymentCardIds = null,
        string? option = null)
    {
        var validation = ValidateCurrentActionPlayer(playerId);
        if (validation is not null) return validation;

        var player = CurrentPlayer;
        var card = player.Hand.FirstOrDefault(candidate => candidate.Id == cardId);
        if (card is null)
            return SchoolActionResult.Fail("card_not_in_hand", "这张牌不在你的手牌中。");
        targetPlayerIds ??= [];
        paymentCardIds ??= [];
        var targets = targetPlayerIds
            .Distinct(StringComparer.Ordinal)
            .Select(FindPlayer)
            .ToList();
        if (targets.Any(target => target is null || !target.Alive))
            return SchoolActionResult.Fail("target_invalid", "目标不存在或已经被劝退。");

        SchoolActionResult? result = card.Kind switch
        {
            SchoolCardKind.RollCall => PlayRollCall(player, card, targets.OfType<SchoolPlayer>().ToList(), paymentCardIds, option),
            SchoolCardKind.Attendance => SchoolActionResult.Fail("attendance_is_response", "签到只能用于响应。"),
            SchoolCardKind.Capsule => PlayCapsule(player, card, targets.OfType<SchoolPlayer>().ToList()),
            SchoolCardKind.Class => PlayClass(player, card, targets.OfType<SchoolPlayer>().ToList()),
            SchoolCardKind.Scholarship => PlayScholarship(player, card, targets.Count),
            SchoolCardKind.SurpriseInspection => PlayInspection(player, card, targets.OfType<SchoolPlayer>().ToList()),
            SchoolCardKind.OpenBookExam => PlayOpenBook(player, card, targets.Count),
            SchoolCardKind.MidtermExam => PlayMassAttendance(player, card, targets.Count, false),
            SchoolCardKind.BroadcastExercise => PlayBroadcast(player, card, targets.OfType<SchoolPlayer>().ToList()),
            SchoolCardKind.EarlyClass or SchoolCardKind.FinalExam or SchoolCardKind.FailureWarning or SchoolCardKind.Homework
                => PlayDelayed(player, card, targets.OfType<SchoolPlayer>().ToList()),
            _ when card.Category == SchoolCardCategory.Equipment => PlayEquipment(player, card, targets.Count),
            _ => SchoolActionResult.Fail("card_not_playable", "当前不能使用这张牌。")
        };

        if (result.Success)
        {
            Version++;
            if (card.Category is SchoolCardCategory.Knowledge or SchoolCardCategory.DelayedKnowledge)
                ApplyKnowledgeCardCharacterEffect(player, option);
        }
        return result;
    }

    public SchoolActionResult Respond(
        string playerId,
        IReadOnlyList<string>? cardIds = null,
        string? option = null,
        string? targetPlayerId = null)
    {
        cardIds ??= [];
        if (Prompt is null || Prompt.PlayerId != playerId)
            return SchoolActionResult.Fail("response_not_expected", "当前不需要你响应。");
        var player = FindPlayer(playerId)!;

        return Prompt.Kind switch
        {
            SchoolPromptKind.DrawChoice => RespondDrawChoice(player, option),
            SchoolPromptKind.Attendance => RespondAttendance(player, cardIds, option),
            SchoolPromptKind.RollCallAfterAttendance => RespondRollCallAfterAttendance(player, cardIds, option),
            SchoolPromptKind.CheatSheetChoice => RespondCheatSheet(player, cardIds, option),
            SchoolPromptKind.ConfiscateChoice => RespondConfiscate(player, cardIds, option),
            SchoolPromptKind.ComboChoice => RespondCombo(player, cardIds, option),
            SchoolPromptKind.DuelAttendance => RespondDuel(player, cardIds, option, targetPlayerId),
            SchoolPromptKind.DyingRescue => RespondDying(player, cardIds, option),
            SchoolPromptKind.OpenBookPick => RespondOpenBook(player, cardIds),
            SchoolPromptKind.HomeworkChoice => RespondHomework(player, cardIds, option),
            SchoolPromptKind.Discard => RespondSpecialDiscard(player, cardIds),
            SchoolPromptKind.PaperExchange => RespondPaperExchange(player, cardIds),
            _ => SchoolActionResult.Fail("response_not_supported", "无法处理当前响应。")
        };
    }

    public SchoolActionResult StudyOvernight(string playerId)
    {
        var validation = ValidateCurrentActionPlayer(playerId);
        if (validation is not null) return validation;
        var player = CurrentPlayer;
        if (player.SkillsUsedThisTurn.Contains("study-overnight"))
            return SchoolActionResult.Fail("skill_already_used", "本回合已经刷夜复习过了。");
        if (player.Gpa <= 1)
            return SchoolActionResult.Fail("gpa_too_low", "绩点为1时不能刷夜复习。");
        player.Gpa--;
        player.SkillsUsedThisTurn.Add("study-overnight");
        DrawCards(player, 2);
        Version++;
        Log.Add($"{player.Name}刷夜复习，消耗1点绩点并摸2张牌。");
        return SchoolActionResult.Ok("studied_overnight");
    }

    public SchoolActionResult StoreOnSchoolBus(string playerId, string cardId)
    {
        var validation = ValidateCurrentActionPlayer(playerId);
        if (validation is not null) return validation;
        var player = CurrentPlayer;
        if (player.Equipment.GetValueOrDefault(EquipmentSlot.Transport)?.Kind != SchoolCardKind.SchoolBus)
            return SchoolActionResult.Fail("school_bus_not_equipped", "你没有装备校车。");
        if (player.SchoolBusCards.Count >= 2)
            return SchoolActionResult.Fail("school_bus_full", "校车最多暂存2张牌。");
        if (player.SkillsUsedThisTurn.Contains("school-bus"))
            return SchoolActionResult.Fail("skill_already_used", "本回合已经向校车存过牌。");
        var card = player.Hand.FirstOrDefault(candidate => candidate.Id == cardId);
        if (card is null)
            return SchoolActionResult.Fail("card_not_in_hand", "这张牌不在你的手牌中。");
        player.Hand.Remove(card);
        player.SchoolBusCards.Add(card);
        player.SkillsUsedThisTurn.Add("school-bus");
        Version++;
        return SchoolActionResult.Ok("school_bus_card_stored");
    }

    public SchoolActionResult ActivateSkill(
        string playerId,
        string skillId,
        IReadOnlyList<string>? targetPlayerIds = null,
        IReadOnlyList<string>? cardIds = null,
        string? option = null)
    {
        var validation = ValidateCurrentActionPlayer(playerId);
        if (validation is not null) return validation;
        var player = CurrentPlayer;
        targetPlayerIds ??= [];
        cardIds ??= [];
        var targets = targetPlayerIds.Select(FindPlayer).ToList();
        if (targets.Any(target => target is null || !target.Alive))
            return SchoolActionResult.Fail("target_invalid", "技能目标无效。");

        SchoolActionResult result = (player.CharacterId, skillId) switch
        {
            ("binbin", "help") => ActivateHelp(player, targets.OfType<SchoolPlayer>().ToList()),
            ("tutu", "dagiao") => ActivateConversion(player, targets.OfType<SchoolPlayer>().ToList(), cardIds, option),
            ("laozhuo", "hearthstone") => ActivateHearthstone(player),
            ("xiaomei", "warmth") => ActivateWarmth(player, targets.OfType<SchoolPlayer>().ToList(), cardIds, option),
            ("dage", "note") => ActivatePaperExchange(player, targets.OfType<SchoolPlayer>().ToList(), cardIds),
            ("laoban", "inspection") => ActivateClassInspection(player, targets.OfType<SchoolPlayer>().ToList()),
            ("baoan", "lock-door") => ActivateLockDoor(player, targets.OfType<SchoolPlayer>().ToList(), cardIds),
            _ => SchoolActionResult.Fail("skill_invalid", "该角色没有这个主动技能。")
        };
        if (result.Success) Version++;
        return result;
    }

    private SchoolActionResult PlayRollCall(
        SchoolPlayer source,
        SchoolCard card,
        IReadOnlyList<SchoolPlayer> targets,
        IReadOnlyList<string> paymentCardIds,
        string? option)
    {
        var unlimited = source.CharacterId == "laoma" ||
            source.Equipment.GetValueOrDefault(EquipmentSlot.Dormitory)?.Kind == SchoolCardKind.StudyDesk;
        if (!unlimited && source.RollCallsUsedThisTurn >= 1)
            return SchoolActionResult.Fail("roll_call_limit", "本回合已经使用过点名。");
        var maxTargets = source.Equipment.GetValueOrDefault(EquipmentSlot.Dormitory)?.Kind == SchoolCardKind.Balcony ? 3 : 1;
        if (targets.Count is < 1 || targets.Count > maxTargets || targets.Contains(source))
            return SchoolActionResult.Fail("target_count_invalid", $"点名需要指定1至{maxTargets}名其他角色。");
        if (targets.Any(target => !IsInAttackRange(source.PlayerId, target.PlayerId)))
            return SchoolActionResult.Fail("target_out_of_range", "至少一名目标不在攻击范围内。");

        var unavoidable = false;
        if (option == "unavoidable")
        {
            if (source.CharacterId != "xueba" || paymentCardIds.Count != 1)
                return SchoolActionResult.Fail("skill_cost_invalid", "刷题需要弃置1张黑色手牌。");
            var payment = source.Hand.FirstOrDefault(candidate => candidate.Id == paymentCardIds[0] && candidate.IsBlack && candidate.Id != card.Id);
            if (payment is null)
                return SchoolActionResult.Fail("skill_cost_invalid", "刷题需要弃置1张黑色手牌。");
            source.Hand.Remove(payment);
            DiscardPile.Add(payment);
            unavoidable = true;
            Log.Add($"{source.Name}发动刷题，本次点名不可响应。");
        }

        ConsumeToDiscard(source, card);
        source.RollCallsUsedThisTurn++;
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.RollCall,
            SourcePlayerId = source.PlayerId,
            SourceCard = card,
            TargetPlayerIds = targets.Select(target => target.PlayerId).ToList(),
            Unavoidable = unavoidable
        };
        Log.Add($"{source.Name}对{string.Join('、', targets.Select(target => target.Name))}使用点名。");
        if (targets.Count == 1 &&
            source.Equipment.GetValueOrDefault(EquipmentSlot.Book)?.Kind == SchoolCardKind.CheatSheet)
        {
            var target = targets[0];
            if (target.Hand.Count > 0)
            {
                _pending.CurrentTargetPlayerId = target.PlayerId;
                Prompt = new SchoolPrompt(
                    SchoolPromptKind.CheatSheetChoice,
                    target.PlayerId,
                    $"{source.Name}的小抄生效：弃1张手牌，或令其摸1张牌。",
                    source.PlayerId,
                    target.PlayerId,
                    card.Id,
                    1,
                    target.Hand.Select(candidate => candidate.Id).ToArray());
                return SchoolActionResult.Ok("roll_call_played", "cheat_sheet_choice_started");
            }
            DrawCards(source, 1);
            Log.Add($"{target.Name}没有手牌可弃，{source.Name}因小抄摸1张牌。");
        }
        ContinueRollCall();
        return SchoolActionResult.Ok("roll_call_played");
    }

    private SchoolActionResult PlayCapsule(SchoolPlayer source, SchoolCard card, IReadOnlyList<SchoolPlayer> targets)
    {
        if (targets.Count > 1 || (targets.Count == 1 && targets[0] != source))
            return SchoolActionResult.Fail("target_invalid", "出牌阶段只能对自己使用胶丸。");
        if (source.Gpa >= source.MaxGpa)
        {
            if (source.CharacterId != "yishen")
                return SchoolActionResult.Fail("gpa_full", "绩点已满，不能使用胶丸。");
            source.MaxGpa++;
            source.Gpa++;
            var uses = source.SkillCounters.GetValueOrDefault("crazy-capsule") + 1;
            source.SkillCounters["crazy-capsule"] = uses;
            if (uses >= 2 && source.AwakenedSkills.Add("gpa-overflow"))
            {
                source.MaxGpa++;
                Log.Add($"{source.Name}觉醒“绩点爆表”，摸牌阶段改为摸3张。");
            }
        }
        else
        {
            Heal(source, 1, "胶丸");
        }
        ConsumeToDiscard(source, card);
        return SchoolActionResult.Ok("capsule_played");
    }

    private SchoolActionResult PlayClass(SchoolPlayer source, SchoolCard card, IReadOnlyList<SchoolPlayer> targets)
    {
        if (targets.Count != 1 || targets[0] == source)
            return SchoolActionResult.Fail("target_count_invalid", "上课需要指定一名其他角色。");
        ConsumeToDiscard(source, card);
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.Duel,
            SourcePlayerId = source.PlayerId,
            SourceCard = card,
            CurrentTargetPlayerId = targets[0].PlayerId,
            DuelOtherPlayerId = source.PlayerId,
            CanRedirectDuel = targets[0].CharacterId == "baobao"
        };
        PromptForDuelAttendance(targets[0]);
        Log.Add($"{source.Name}对{targets[0].Name}使用上课。");
        return SchoolActionResult.Ok("class_played");
    }

    private SchoolActionResult PlayScholarship(SchoolPlayer source, SchoolCard card, int targetCount)
    {
        if (targetCount != 0)
            return SchoolActionResult.Fail("target_count_invalid", "奖学金不需要目标。");
        ConsumeToDiscard(source, card);
        DrawCards(source, 2);
        return SchoolActionResult.Ok("scholarship_played");
    }

    private SchoolActionResult PlayInspection(SchoolPlayer source, SchoolCard card, IReadOnlyList<SchoolPlayer> targets)
    {
        if (targets.Count != 1 || targets[0] == source)
            return SchoolActionResult.Fail("target_count_invalid", "突击检查需要指定一名其他角色。");
        var target = targets[0];
        var candidates = TargetDiscardCandidates(target);
        if (candidates.Count == 0)
            return SchoolActionResult.Fail("target_has_no_cards", "目标没有可弃置的牌。");
        ConsumeToDiscard(source, card);
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.InspectionDiscard,
            SourcePlayerId = source.PlayerId,
            SourceCard = card,
            CurrentTargetPlayerId = target.PlayerId
        };
        Prompt = new SchoolPrompt(
            SchoolPromptKind.Discard,
            target.PlayerId,
            "你受到突击检查，请选择1张手牌或装备弃置。",
            source.PlayerId,
            target.PlayerId,
            card.Id,
            1,
            candidates);
        return SchoolActionResult.Ok("inspection_played");
    }

    private SchoolActionResult PlayOpenBook(SchoolPlayer source, SchoolCard card, int targetCount)
    {
        if (targetCount != 0)
            return SchoolActionResult.Fail("target_count_invalid", "开卷考不需要目标。");
        ConsumeToDiscard(source, card);
        OpenBookPool.Clear();
        var required = Players.Count(player => player.Alive);
        while (OpenBookPool.Count < required && TryDrawTopCard(out var revealed))
        {
            if (revealed.Category == SchoolCardCategory.Event)
            {
                ResolveEvent(revealed);
                DiscardPile.Add(revealed);
            }
            else
            {
                OpenBookPool.Add(revealed);
            }
        }
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.OpenBook,
            SourcePlayerId = source.PlayerId,
            SourceCard = card,
            TargetPlayerIds = AliveOrderFrom(source.SeatIndex).Select(player => player.PlayerId).ToList()
        };
        ContinueOpenBook();
        return SchoolActionResult.Ok("open_book_played");
    }

    private SchoolActionResult PlayMassAttendance(SchoolPlayer source, SchoolCard card, int targetCount, bool broadcast)
    {
        if (targetCount != 0)
            return SchoolActionResult.Fail("target_count_invalid", "期中考试不需要指定目标。");
        ConsumeToDiscard(source, card);
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.MassAttendance,
            SourcePlayerId = source.PlayerId,
            SourceCard = card,
            TargetPlayerIds = AliveOrderFrom(source.SeatIndex)
                .Where(player => player != source)
                .Select(player => player.PlayerId)
                .ToList()
        };
        ContinueMassAttendance();
        return SchoolActionResult.Ok("midterm_played");
    }

    private SchoolActionResult PlayBroadcast(SchoolPlayer source, SchoolCard card, IReadOnlyList<SchoolPlayer> targets)
    {
        if (targets.Count != 1 || targets[0] == source)
            return SchoolActionResult.Fail("target_count_invalid", "广播操检查需要指定一名其他角色。");
        var center = targets[0];
        ConsumeToDiscard(source, card);
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.MassAttendance,
            SourcePlayerId = source.PlayerId,
            SourceCard = card,
            TargetPlayerIds = AliveOrderFrom(center.SeatIndex)
                .Where(player => player != source &&
                    (player == center || DistanceBetween(center.PlayerId, player.PlayerId) <= AttackRange(center.PlayerId)))
                .Select(player => player.PlayerId)
                .ToList()
        };
        ContinueMassAttendance();
        return SchoolActionResult.Ok("broadcast_played");
    }

    private SchoolActionResult PlayDelayed(SchoolPlayer source, SchoolCard card, IReadOnlyList<SchoolPlayer> targets)
    {
        if (targets.Count != 1)
            return SchoolActionResult.Fail("target_count_invalid", "延时知识牌需要指定一名角色。");
        var target = targets[0];
        if (card.Kind != SchoolCardKind.Homework && target.DelayedCards.Any(candidate => candidate.Kind == card.Kind))
            return SchoolActionResult.Fail("delayed_card_duplicate", "目标的待办事项中已有同名牌。");
        source.Hand.Remove(card);
        target.DelayedCards.Add(card);
        Log.Add($"{source.Name}将{card.Name}放入{target.Name}的待办事项。");
        return SchoolActionResult.Ok("delayed_card_played");
    }

    private SchoolActionResult PlayEquipment(SchoolPlayer source, SchoolCard card, int targetCount)
    {
        if (targetCount != 0 || card.EquipmentSlot is null)
            return SchoolActionResult.Fail("target_count_invalid", "装备牌只能装备给自己。");
        source.Hand.Remove(card);
        var slot = card.EquipmentSlot.Value;
        if (source.Equipment.Remove(slot, out var replaced))
        {
            DiscardPile.Add(replaced);
            if (replaced.Kind == SchoolCardKind.ConvenienceStore)
                Heal(source, 1, "失去小卖部");
            if (replaced.Kind == SchoolCardKind.SchoolBus && source.SchoolBusCards.Count > 0)
            {
                source.Hand.AddRange(source.SchoolBusCards);
                source.SchoolBusCards.Clear();
            }
        }
        source.Equipment[slot] = card;
        Log.Add($"{source.Name}装备了{card.Name}。");
        return SchoolActionResult.Ok("equipment_played");
    }

    private void ContinueRollCall()
    {
        if (_pending?.Kind != ResolutionKind.RollCall || Phase == SchoolPhase.Finished) return;
        while (_pending.TargetPlayerIds.Count > 0)
        {
            var targetId = _pending.TargetPlayerIds[0];
            _pending.TargetPlayerIds.RemoveAt(0);
            var target = FindPlayer(targetId);
            if (target is null || !target.Alive) continue;

            if (target.RollCallImmuneThisTurn ||
                (_pending.SourceCard!.IsBlack && target.Equipment.GetValueOrDefault(EquipmentSlot.TeachingBuilding)?.Kind == SchoolCardKind.AccessControl) ||
                (target.CharacterId == "yunyun" && _pending.SourceCard.IsRed))
            {
                Log.Add($"{target.Name}令本次点名无效。");
                continue;
            }

            _pending.CurrentTargetPlayerId = target.PlayerId;
            var required = target.CharacterId == "yunyun" && _pending.SourceCard.IsBlack ? 2 : 1;
            if (target.Equipment.GetValueOrDefault(EquipmentSlot.TeachingBuilding)?.Kind == SchoolCardKind.AirConditionedClassroom)
            {
                var judgment = DrawJudgmentCard();
                if (judgment.IsRed)
                {
                    required--;
                    Log.Add($"{target.Name}的空调教室判定成功，视为打出1张签到。");
                }
            }
            if (required <= 0)
            {
                Log.Add($"{target.Name}抵消了点名。");
                if (PromptRollCallAfterAttendance(target)) return;
                continue;
            }
            if (_pending.Unavoidable || AttendanceDisabledThisTurn)
            {
                ApplyPendingDamage(target, SchoolCardKind.RollCall);
                if (_dying is not null || Prompt is not null) return;
                continue;
            }
            Prompt = new SchoolPrompt(
                SchoolPromptKind.Attendance,
                target.PlayerId,
                $"{FindPlayer(_pending.SourcePlayerId ?? string.Empty)!.Name}对你点名，请打出{required}张签到或放弃。",
                _pending.SourcePlayerId,
                target.PlayerId,
                _pending.SourceCard.Id,
                required,
                target.Hand.Where(card => card.Kind == SchoolCardKind.Attendance).Select(card => card.Id).ToArray());
            return;
        }
        CompletePendingResolution();
    }

    private void ContinueMassAttendance()
    {
        if (_pending?.Kind != ResolutionKind.MassAttendance || Phase == SchoolPhase.Finished) return;
        while (_pending.TargetPlayerIds.Count > 0)
        {
            var target = FindPlayer(_pending.TargetPlayerIds[0]);
            _pending.TargetPlayerIds.RemoveAt(0);
            if (target is null || !target.Alive) continue;
            if (target.Equipment.GetValueOrDefault(EquipmentSlot.TeachingBuilding)?.Kind == SchoolCardKind.MosquitoNet)
            {
                Log.Add($"{target.Name}的蚊帐令{_pending.SourceCard!.Name}无效。");
                continue;
            }
            _pending.CurrentTargetPlayerId = target.PlayerId;
            var satisfied = false;
            if (target.Equipment.GetValueOrDefault(EquipmentSlot.TeachingBuilding)?.Kind == SchoolCardKind.AirConditionedClassroom)
            {
                var judgment = DrawJudgmentCard();
                satisfied = judgment.IsRed;
            }
            if (satisfied)
            {
                Log.Add($"{target.Name}通过空调教室响应了检查。");
                continue;
            }
            if (AttendanceDisabledThisTurn)
            {
                ApplyPendingDamage(target, _pending.SourceCard!.Kind);
                if (_dying is not null) return;
                continue;
            }
            Prompt = new SchoolPrompt(
                SchoolPromptKind.Attendance,
                target.PlayerId,
                $"请打出1张签到响应{_pending.SourceCard!.Name}，或放弃。",
                _pending.SourcePlayerId,
                target.PlayerId,
                _pending.SourceCard.Id,
                1,
                target.Hand.Where(card => card.Kind == SchoolCardKind.Attendance).Select(card => card.Id).ToArray());
            return;
        }
        CompletePendingResolution();
    }

    private void PromptForDuelAttendance(SchoolPlayer player)
    {
        if (_pending?.Kind != ResolutionKind.Duel) return;
        if (AttendanceDisabledThisTurn)
        {
            DamagePlayer(FindPlayer(_pending.SourcePlayerId ?? string.Empty), player, 1, SchoolCardKind.Class);
            if (_dying is null) CompletePendingResolution();
            return;
        }
        Prompt = new SchoolPrompt(
            SchoolPromptKind.DuelAttendance,
            player.PlayerId,
            "请打出1张签到继续上课，或放弃并损失1点绩点。",
            _pending.DuelOtherPlayerId,
            player.PlayerId,
            _pending.SourceCard?.Id,
            1,
            player.Hand.Where(card => card.Kind == SchoolCardKind.Attendance).Select(card => card.Id).ToArray(),
            _pending.CanRedirectDuel
                ? Players.Where(candidate => candidate.Alive && candidate != player).Select(candidate => candidate.PlayerId).ToArray()
                : null);
    }

    private SchoolActionResult RespondDrawChoice(SchoolPlayer player, string? option)
    {
        Prompt = null;
        CompleteDrawPhase(option == "lying_flat");
        return SchoolActionResult.Ok("draw_choice_resolved");
    }

    private SchoolActionResult RespondAttendance(SchoolPlayer player, IReadOnlyList<string> cardIds, string? option)
    {
        if (_pending is null)
            return SchoolActionResult.Fail("response_context_missing", "响应上下文已经失效。");
        var passed = option == "pass";
        if (!passed)
        {
            if (cardIds.Count != Prompt!.RequiredCount || cardIds.Distinct(StringComparer.Ordinal).Count() != cardIds.Count)
                return SchoolActionResult.Fail("attendance_count_invalid", $"需要打出{Prompt.RequiredCount}张签到。");
            var cards = cardIds.Select(id => player.Hand.FirstOrDefault(card => card.Id == id && card.Kind == SchoolCardKind.Attendance)).ToList();
            if (cards.Any(card => card is null))
                return SchoolActionResult.Fail("attendance_invalid", "选择的牌不是有效签到。");
            foreach (var card in cards.OfType<SchoolCard>()) ConsumeToDiscard(player, card);
            Log.Add($"{player.Name}打出签到，抵消了{_pending.SourceCard!.Name}。");
        }

        Prompt = null;
        if (passed)
        {
            ApplyPendingDamage(player, _pending.SourceCard!.Kind);
            if (_dying is not null || Prompt is not null)
            {
                Version++;
                return SchoolActionResult.Ok("attendance_passed");
            }
        }
        else if (_pending.Kind == ResolutionKind.RollCall && PromptRollCallAfterAttendance(player))
        {
            Version++;
            return SchoolActionResult.Ok("attendance_played", "roll_call_follow_up_offered");
        }
        Version++;
        if (_pending?.Kind == ResolutionKind.RollCall) ContinueRollCall();
        else ContinueMassAttendance();
        return SchoolActionResult.Ok(passed ? "attendance_passed" : "attendance_played");
    }

    private SchoolActionResult RespondCheatSheet(
        SchoolPlayer player,
        IReadOnlyList<string> cardIds,
        string? option)
    {
        if (_pending?.Kind != ResolutionKind.RollCall || _pending.CurrentTargetPlayerId != player.PlayerId)
            return SchoolActionResult.Fail("cheat_sheet_context_missing", "小抄响应已经失效。");
        var source = FindPlayer(_pending.SourcePlayerId ?? string.Empty);
        if (source is null)
            return SchoolActionResult.Fail("cheat_sheet_context_missing", "点名来源已经失效。");

        if (option == "discard")
        {
            if (cardIds.Count != 1)
                return SchoolActionResult.Fail("cheat_sheet_card_required", "请选择1张手牌弃置。");
            var payment = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
            if (payment is null)
                return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在手牌中。");
            ConsumeToDiscard(player, payment);
            Log.Add($"{player.Name}因小抄弃置1张手牌。");
        }
        else if (option == "draw")
        {
            DrawCards(source, 1);
            Log.Add($"{player.Name}选择令{source.Name}因小抄摸1张牌。");
        }
        else
        {
            return SchoolActionResult.Fail("cheat_sheet_option_invalid", "请选择弃牌或令来源摸牌。");
        }

        Prompt = null;
        Version++;
        ContinueRollCall();
        return SchoolActionResult.Ok("cheat_sheet_resolved");
    }

    private bool PromptRollCallAfterAttendance(SchoolPlayer target)
    {
        if (_pending?.Kind != ResolutionKind.RollCall) return false;
        var source = FindPlayer(_pending.SourcePlayerId ?? string.Empty);
        if (source is null || !source.Alive) return false;
        var dormitory = source.Equipment.GetValueOrDefault(EquipmentSlot.Dormitory)?.Kind;
        IReadOnlyList<string> candidates;
        string message;
        int required;
        if (dormitory == SchoolCardKind.ClothesPole)
        {
            candidates = source.Hand
                .Where(card => card.Kind == SchoolCardKind.RollCall)
                .Select(card => card.Id)
                .ToArray();
            required = 1;
            message = $"{target.Name}抵消了点名：可发动长杆晾衣架，再对其使用1张点名。";
        }
        else if (dormitory == SchoolCardKind.FoldingChair)
        {
            candidates = source.Hand.Select(card => card.Id).ToArray();
            required = 2;
            message = $"{target.Name}抵消了点名：可发动折叠椅，弃2张手牌令本次点名强制命中。";
        }
        else
        {
            return false;
        }
        if (candidates.Count < required) return false;

        _pending.CurrentTargetPlayerId = target.PlayerId;
        Prompt = new SchoolPrompt(
            SchoolPromptKind.RollCallAfterAttendance,
            source.PlayerId,
            message,
            source.PlayerId,
            target.PlayerId,
            _pending.SourceCard?.Id,
            required,
            candidates);
        return true;
    }

    private SchoolActionResult RespondRollCallAfterAttendance(
        SchoolPlayer source,
        IReadOnlyList<string> cardIds,
        string? option)
    {
        if (_pending?.Kind != ResolutionKind.RollCall || _pending.SourcePlayerId != source.PlayerId)
            return SchoolActionResult.Fail("roll_call_follow_up_missing", "点名追加响应已经失效。");
        var target = FindPlayer(_pending.CurrentTargetPlayerId ?? string.Empty);
        if (target is null || !target.Alive)
            return SchoolActionResult.Fail("target_invalid", "追加点名的目标已经失效。");

        if (option == "pass")
        {
            Prompt = null;
            Version++;
            ContinueRollCall();
            return SchoolActionResult.Ok("roll_call_follow_up_passed");
        }

        var dormitory = source.Equipment.GetValueOrDefault(EquipmentSlot.Dormitory)?.Kind;
        if (dormitory == SchoolCardKind.ClothesPole && option == "follow_up")
        {
            if (cardIds.Count != 1)
                return SchoolActionResult.Fail("follow_up_card_required", "长杆晾衣架需要选择1张点名。");
            var followUp = source.Hand.FirstOrDefault(card => card.Id == cardIds[0] && card.Kind == SchoolCardKind.RollCall);
            if (followUp is null)
                return SchoolActionResult.Fail("follow_up_card_invalid", "选择的牌不是可用点名。");
            ConsumeToDiscard(source, followUp);
            source.RollCallsUsedThisTurn++;
            _pending.SourceCard = followUp;
            _pending.TargetPlayerIds.Insert(0, target.PlayerId);
            Prompt = null;
            Log.Add($"{source.Name}发动长杆晾衣架，再次对{target.Name}使用点名。");
            Version++;
            ContinueRollCall();
            return SchoolActionResult.Ok("clothes_pole_follow_up_played");
        }

        if (dormitory == SchoolCardKind.FoldingChair && option == "force_hit")
        {
            if (cardIds.Count != 2 || cardIds.Distinct(StringComparer.Ordinal).Count() != 2)
                return SchoolActionResult.Fail("folding_chair_cost_invalid", "折叠椅需要弃置2张不同的手牌。");
            var payments = cardIds.Select(id => source.Hand.FirstOrDefault(card => card.Id == id)).ToList();
            if (payments.Any(card => card is null))
                return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在手牌中。");
            foreach (var payment in payments.OfType<SchoolCard>()) ConsumeToDiscard(source, payment);
            Prompt = null;
            Log.Add($"{source.Name}发动折叠椅，令对{target.Name}的点名强制命中。");
            ApplyPendingDamage(target, SchoolCardKind.RollCall);
            Version++;
            if (_dying is null && Prompt is null) ContinueRollCall();
            return SchoolActionResult.Ok("folding_chair_force_hit");
        }

        return SchoolActionResult.Fail("roll_call_follow_up_invalid", "追加点名的选择无效。");
    }

    private SchoolActionResult RespondCombo(
        SchoolPlayer source,
        IReadOnlyList<string> cardIds,
        string? option)
    {
        if (_pending?.Kind != ResolutionKind.RollCall || _pending.SourcePlayerId != source.PlayerId)
            return SchoolActionResult.Fail("combo_context_missing", "连招响应已经失效。");
        var target = FindPlayer(_pending.CurrentTargetPlayerId ?? string.Empty);
        if (target is null || !target.Alive)
            return SchoolActionResult.Fail("target_invalid", "连招目标已经失效。");

        if (option == "pass")
        {
            Prompt = null;
            Version++;
            ContinueRollCall();
            return SchoolActionResult.Ok("combo_passed");
        }
        if (option != "combo" || cardIds.Count != 1 || source.SkillsUsedThisTurn.Contains("combo"))
            return SchoolActionResult.Fail("combo_cost_invalid", "连招需要选择1张手牌，且每回合限一次。");
        var payment = source.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
        if (payment is null)
            return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在手牌中。");

        ConsumeToDiscard(source, payment);
        source.SkillsUsedThisTurn.Add("combo");
        Prompt = null;
        Log.Add($"{source.Name}发动连招，令{target.Name}再损失1点绩点。");
        DamagePlayer(source, target, 1, SchoolCardKind.Combo);
        Version++;
        if (_dying is null) ContinueRollCall();
        return SchoolActionResult.Ok("combo_used");
    }

    private SchoolActionResult RespondConfiscate(
        SchoolPlayer source,
        IReadOnlyList<string> cardIds,
        string? option)
    {
        if (_pending?.Kind != ResolutionKind.RollCall || _pending.SourcePlayerId != source.PlayerId)
            return SchoolActionResult.Fail("confiscate_context_missing", "查寝没收响应已经失效。");
        var target = FindPlayer(_pending.CurrentTargetPlayerId ?? string.Empty);
        if (target is null || !target.Alive)
            return SchoolActionResult.Fail("target_invalid", "查寝没收的目标已经失效。");

        if (option == "confiscate")
        {
            if (cardIds.Count != 1 || !target.Equipment.Values.Any(card => card.Id == cardIds[0]))
                return SchoolActionResult.Fail("confiscate_card_invalid", "请选择目标装备区中的1张牌。");
            var equipment = target.Equipment.Values.Single(card => card.Id == cardIds[0]);
            if (!TryDiscardOwnedCard(target, equipment.Id))
                return SchoolActionResult.Fail("confiscate_card_invalid", "选择的装备已经失效。");
            Log.Add($"{source.Name}用学生会工作证没收了{target.Name}的{equipment.Name}。");
        }
        else if (option != "pass")
        {
            return SchoolActionResult.Fail("confiscate_option_invalid", "请选择没收装备或不发动。");
        }

        Prompt = null;
        Version++;
        if (!PromptComboChoice(source, target)) ContinueRollCall();
        return SchoolActionResult.Ok(option == "confiscate" ? "equipment_confiscated" : "confiscate_passed");
    }

    private SchoolActionResult RespondDuel(
        SchoolPlayer player,
        IReadOnlyList<string> cardIds,
        string? option,
        string? redirectTargetPlayerId)
    {
        if (_pending?.Kind != ResolutionKind.Duel)
            return SchoolActionResult.Fail("response_context_missing", "上课响应已经失效。");
        if (option == "redirect")
        {
            if (!_pending.CanRedirectDuel || player.CharacterId != "baobao" || cardIds.Count != 1)
                return SchoolActionResult.Fail("redirect_invalid", "当前不能转移上课目标。");
            var payment = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
            var target = FindPlayer(redirectTargetPlayerId ?? string.Empty);
            if (payment is null || target is null || !target.Alive || target == player)
                return SchoolActionResult.Fail("redirect_invalid", "转移目标或弃牌无效。");
            ConsumeToDiscard(player, payment);
            _pending.CurrentTargetPlayerId = target.PlayerId;
            _pending.DuelOtherPlayerId = _pending.SourcePlayerId;
            _pending.CanRedirectDuel = false;
            Prompt = null;
            PromptForDuelAttendance(target);
            Version++;
            return SchoolActionResult.Ok("duel_redirected");
        }
        if (option == "pass")
        {
            Prompt = null;
            DamagePlayer(FindPlayer(_pending.DuelOtherPlayerId ?? string.Empty), player, 1, SchoolCardKind.Class);
            if (_dying is null) CompletePendingResolution();
            Version++;
            return SchoolActionResult.Ok("duel_passed");
        }
        if (cardIds.Count != 1)
            return SchoolActionResult.Fail("attendance_count_invalid", "上课响应需要打出1张签到。");
        var attendance = player.Hand.FirstOrDefault(card => card.Id == cardIds[0] && card.Kind == SchoolCardKind.Attendance);
        if (attendance is null)
            return SchoolActionResult.Fail("attendance_invalid", "选择的牌不是签到。");
        ConsumeToDiscard(player, attendance);
        var nextId = _pending.DuelOtherPlayerId!;
        _pending.DuelOtherPlayerId = player.PlayerId;
        _pending.CurrentTargetPlayerId = nextId;
        _pending.CanRedirectDuel = false;
        Prompt = null;
        PromptForDuelAttendance(FindPlayer(nextId)!);
        Version++;
        return SchoolActionResult.Ok("duel_attendance_played");
    }

    private SchoolActionResult RespondDying(SchoolPlayer responder, IReadOnlyList<string> cardIds, string? option)
    {
        if (_dying is null)
            return SchoolActionResult.Fail("dying_context_missing", "挂科边缘状态已经结束。");
        var dyingPlayer = FindPlayer(_dying.DyingPlayerId)!;
        if (option == "uniform")
        {
            if (responder != dyingPlayer ||
                responder.Equipment.GetValueOrDefault(EquipmentSlot.Clothing)?.Kind != SchoolCardKind.SchoolUniform ||
                cardIds.Count != 1)
                return SchoolActionResult.Fail("uniform_rescue_invalid", "当前不能用校服自救。");
            var equipment = responder.Equipment.Values.FirstOrDefault(card => card.Id == cardIds[0]);
            if (equipment is null)
                return SchoolActionResult.Fail("uniform_rescue_invalid", "请选择一件装备弃置。");
            responder.Equipment.Remove(equipment.EquipmentSlot!.Value);
            DiscardPile.Add(equipment);
            HealDyingPlayer(dyingPlayer, 1, "校服");
        }
        else if (option != "pass")
        {
            if (cardIds.Count == 0 || cardIds.Distinct(StringComparer.Ordinal).Count() != cardIds.Count)
                return SchoolActionResult.Fail("capsule_required", "请选择胶丸或放弃救援。");
            var capsules = cardIds.Select(id => responder.Hand.FirstOrDefault(card => card.Id == id && card.Kind == SchoolCardKind.Capsule)).ToList();
            if (capsules.Any(card => card is null))
                return SchoolActionResult.Fail("capsule_required", "救援只能使用胶丸。");
            foreach (var capsule in capsules.OfType<SchoolCard>())
            {
                ConsumeToDiscard(responder, capsule);
                HealDyingPlayer(dyingPlayer, 1, "胶丸救援");
            }
        }

        Prompt = null;
        Version++;
        if (dyingPlayer.Gpa > 0)
        {
            Log.Add($"{dyingPlayer.Name}脱离挂科边缘。");
            _dying = null;
            ContinueAfterInterruption();
            return SchoolActionResult.Ok("player_rescued");
        }

        _dying.ResponderIndex++;
        if (_dying.ResponderIndex >= _dying.ResponderPlayerIds.Count)
        {
            EliminatePlayer(dyingPlayer, _dying.SourcePlayerId);
            _dying = null;
            if (Phase != SchoolPhase.Finished) ContinueAfterInterruption();
            return SchoolActionResult.Ok("player_eliminated");
        }
        PromptNextRescuer();
        return SchoolActionResult.Ok("rescue_passed");
    }

    private SchoolActionResult RespondOpenBook(SchoolPlayer player, IReadOnlyList<string> cardIds)
    {
        if (_pending?.Kind != ResolutionKind.OpenBook || cardIds.Count != 1)
            return SchoolActionResult.Fail("open_book_pick_invalid", "请选择开卷考牌池中的1张牌。");
        var card = OpenBookPool.FirstOrDefault(candidate => candidate.Id == cardIds[0]);
        if (card is null)
            return SchoolActionResult.Fail("open_book_pick_invalid", "这张牌不在开卷考牌池中。");
        OpenBookPool.Remove(card);
        player.Hand.Add(card);
        _pending.TargetPlayerIds.Remove(player.PlayerId);
        Prompt = null;
        CheckAwakening(player);
        ContinueOpenBook();
        Version++;
        return SchoolActionResult.Ok("open_book_card_picked");
    }

    private SchoolActionResult RespondHomework(SchoolPlayer player, IReadOnlyList<string> cardIds, string? option)
    {
        if (_pending?.Kind != ResolutionKind.Homework || _pending.SourceCard is null)
            return SchoolActionResult.Fail("homework_context_missing", "作业响应已经失效。");
        var homework = _pending.SourceCard;
        Prompt = null;
        if (option == "complete")
        {
            if (cardIds.Count != 1)
                return SchoolActionResult.Fail("homework_card_required", "完成作业需要弃置1张手牌。");
            var payment = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
            if (payment is null)
                return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在手牌中。");
            ConsumeToDiscard(player, payment);
            player.DelayedCards.Remove(homework);
            DiscardPile.Add(homework);
            Log.Add($"{player.Name}完成了作业。");
        }
        else
        {
            DamagePlayer(null, player, 1, SchoolCardKind.Homework);
            if (_dying is not null) return SchoolActionResult.Ok("homework_failed");
        }
        _pending = null;
        ContinueTurnOpening();
        Version++;
        return SchoolActionResult.Ok("homework_resolved");
    }

    private SchoolActionResult RespondSpecialDiscard(SchoolPlayer player, IReadOnlyList<string> cardIds)
    {
        if (_pending?.Kind is not (ResolutionKind.InspectionDiscard or ResolutionKind.SkillDiscard))
            return DiscardCards(player.PlayerId, cardIds);
        if (cardIds.Count != Prompt!.RequiredCount || cardIds.Distinct(StringComparer.Ordinal).Count() != cardIds.Count)
            return SchoolActionResult.Fail("discard_count_invalid", $"必须选择{Prompt.RequiredCount}张牌。");
        foreach (var id in cardIds)
        {
            if (!TryDiscardOwnedCard(player, id))
                return SchoolActionResult.Fail("discard_card_invalid", "选择的牌不在手牌或装备区中。");
        }
        Prompt = null;
        _pending = null;
        CompletePendingResolution();
        Version++;
        return SchoolActionResult.Ok("special_discard_completed");
    }

    private SchoolActionResult RespondPaperExchange(SchoolPlayer player, IReadOnlyList<string> cardIds)
    {
        if (_pending?.Kind != ResolutionKind.PaperExchange || cardIds.Count != 1)
            return SchoolActionResult.Fail("paper_exchange_invalid", "请选择1张手牌交换。");
        var targetCard = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
        var source = FindPlayer(_pending.SourcePlayerId ?? string.Empty)!;
        var sourceCard = source.Hand.FirstOrDefault(card => card.Id == _pending.PaymentCardId);
        if (targetCard is null || sourceCard is null)
            return SchoolActionResult.Fail("paper_exchange_invalid", "用于交换的手牌已不存在。");
        player.Hand.Remove(targetCard);
        source.Hand.Remove(sourceCard);
        player.Hand.Add(sourceCard);
        source.Hand.Add(targetCard);
        Prompt = null;
        _pending = null;
        Version++;
        Log.Add($"{source.Name}与{player.Name}交换了手牌。");
        return SchoolActionResult.Ok("paper_exchanged");
    }

    private void ContinueOpenBook()
    {
        if (_pending?.Kind != ResolutionKind.OpenBook) return;
        while (_pending.TargetPlayerIds.Count > 0)
        {
            var player = FindPlayer(_pending.TargetPlayerIds[0]);
            if (player is null || !player.Alive)
            {
                _pending.TargetPlayerIds.RemoveAt(0);
                continue;
            }
            Prompt = new SchoolPrompt(
                SchoolPromptKind.OpenBookPick,
                player.PlayerId,
                "请从开卷考牌池中选择1张牌。",
                _pending.SourcePlayerId,
                player.PlayerId,
                _pending.SourceCard?.Id,
                1,
                OpenBookPool.Select(card => card.Id).ToArray());
            return;
        }
        foreach (var remaining in OpenBookPool) DiscardPile.Add(remaining);
        OpenBookPool.Clear();
        CompletePendingResolution();
    }

    private void ResolveDelayedCard(SchoolPlayer player, SchoolCard delayed)
    {
        if (!player.DelayedCards.Contains(delayed))
        {
            ContinueTurnOpening();
            return;
        }
        var judgment = DrawJudgmentCard();
        switch (delayed.Kind)
        {
            case SchoolCardKind.EarlyClass:
                player.DelayedCards.Remove(delayed);
                DiscardPile.Add(delayed);
                if (judgment.IsBlack) player.SkipActionPhase = true;
                ContinueTurnOpening();
                break;
            case SchoolCardKind.FinalExam:
                player.DelayedCards.Remove(delayed);
                if (judgment.Suit == SchoolSuit.Spades)
                {
                    DiscardPile.Add(delayed);
                    _pending = new PendingResolution { Kind = ResolutionKind.OpeningDamage, SourceCard = delayed };
                    DamagePlayer(null, player, 3, SchoolCardKind.FinalExam);
                    if (_dying is null)
                    {
                        _pending = null;
                        ContinueTurnOpening();
                    }
                }
                else
                {
                    var next = Players[NextAliveIndex(player.SeatIndex)];
                    if (next.DelayedCards.Any(card => card.Kind == SchoolCardKind.FinalExam))
                        DiscardPile.Add(delayed);
                    else
                        next.DelayedCards.Add(delayed);
                    ContinueTurnOpening();
                }
                break;
            case SchoolCardKind.FailureWarning:
                player.DelayedCards.Remove(delayed);
                DiscardPile.Add(delayed);
                if (judgment.Suit != SchoolSuit.Hearts && player.Hand.Count > 0)
                {
                    var count = Math.Min(2, player.Hand.Count);
                    _pending = new PendingResolution { Kind = ResolutionKind.OpeningDiscard, SourceCard = delayed };
                    Prompt = new SchoolPrompt(
                        SchoolPromptKind.Discard,
                        player.PlayerId,
                        $"挂科预警生效，请弃置{count}张手牌。",
                        RequiredCount: count,
                        CandidateCardIds: player.Hand.Select(card => card.Id).ToArray());
                }
                else
                    ContinueTurnOpening();
                break;
            case SchoolCardKind.Homework:
                if (judgment.IsRed && player.Hand.Count > 0)
                {
                    _pending = new PendingResolution { Kind = ResolutionKind.Homework, SourceCard = delayed };
                    Prompt = new SchoolPrompt(
                        SchoolPromptKind.HomeworkChoice,
                        player.PlayerId,
                        "判定为红色：可弃1张手牌完成作业；放弃则损失1点绩点且作业保留。",
                        SourceCardId: delayed.Id,
                        CandidateCardIds: player.Hand.Select(card => card.Id).ToArray());
                }
                else
                {
                    _pending = new PendingResolution { Kind = ResolutionKind.OpeningDamage, SourceCard = delayed };
                    DamagePlayer(null, player, 1, SchoolCardKind.Homework);
                    if (_dying is null)
                    {
                        _pending = null;
                        ContinueTurnOpening();
                    }
                }
                break;
            default:
                ContinueTurnOpening();
                break;
        }
    }

    private void ApplyPendingDamage(SchoolPlayer target, SchoolCardKind kind)
    {
        if (_pending is null) return;
        var source = FindPlayer(_pending.SourcePlayerId ?? string.Empty);
        var amount = 1;
        if (kind == SchoolCardKind.RollCall)
        {
            if (target.Hand.Count == 0 && source?.Equipment.GetValueOrDefault(EquipmentSlot.Book)?.Kind == SchoolCardKind.ExamWorkbook)
                amount++;
            if (target.Equipment.GetValueOrDefault(EquipmentSlot.TeachingBuilding)?.Kind == SchoolCardKind.MosquitoNet)
                amount++;
        }
        var before = target.Gpa;
        DamagePlayer(source, target, amount, kind);
        if (kind == SchoolCardKind.RollCall &&
            target.Alive && target.Gpa < before && _dying is null && source is not null)
        {
            _pending.CurrentTargetPlayerId = target.PlayerId;
            if (source.Equipment.GetValueOrDefault(EquipmentSlot.Book)?.Kind == SchoolCardKind.StudentUnionCard &&
                target.Equipment.Count > 0)
            {
                Prompt = new SchoolPrompt(
                    SchoolPromptKind.ConfiscateChoice,
                    source.PlayerId,
                    $"点名已命中{target.Name}：可用学生会工作证没收其1件装备。",
                    source.PlayerId,
                    target.PlayerId,
                    _pending.SourceCard?.Id,
                    1,
                    target.Equipment.Values.Select(card => card.Id).ToArray());
            }
            else
            {
                PromptComboChoice(source, target);
            }
        }
    }

    private bool PromptComboChoice(SchoolPlayer source, SchoolPlayer target)
    {
        if (source.CharacterId != "aqiang" ||
            source.SkillsUsedThisTurn.Contains("combo") || source.Hand.Count == 0 || !target.Alive)
            return false;
        _pending!.CurrentTargetPlayerId = target.PlayerId;
        Prompt = new SchoolPrompt(
            SchoolPromptKind.ComboChoice,
            source.PlayerId,
            $"点名已命中{target.Name}：可发动连招，弃1张手牌令其再损失1点绩点。",
            source.PlayerId,
            target.PlayerId,
            _pending.SourceCard?.Id,
            1,
            source.Hand.Select(card => card.Id).ToArray());
        return true;
    }

    private void DamagePlayer(SchoolPlayer? source, SchoolPlayer target, int amount, SchoolCardKind kind)
    {
        if (!target.Alive || amount <= 0) return;
        var ignoresClothing = source?.Equipment.GetValueOrDefault(EquipmentSlot.Book)?.Kind == SchoolCardKind.OxfordDictionary;
        if (!ignoresClothing && target.Equipment.GetValueOrDefault(EquipmentSlot.Clothing)?.Kind == SchoolCardKind.DownJacket &&
            kind is SchoolCardKind.RollCall or SchoolCardKind.FinalExam)
            amount--;
        if (kind == SchoolCardKind.RollCall && target.CharacterId == "daxiong" && amount > 0)
            amount = 1;
        if (target.Equipment.GetValueOrDefault(EquipmentSlot.TeachingBuilding)?.Kind == SchoolCardKind.ConvenienceStore)
            amount = Math.Min(1, amount);
        amount = Math.Max(0, amount);
        if (amount == 0)
        {
            Log.Add($"{target.Name}防止了本次绩点损失。");
            return;
        }

        target.Gpa -= amount;
        target.DamageTakenThisTurn += amount;
        if (source is not null)
        {
            source.DamageDealt += amount;
            if (source.CharacterId == "mimi")
            {
                var awakened = source.DamageDealt >= 3 && source.AwakenedSkills.Add("big-eater");
                if (awakened) Log.Add($"{source.Name}觉醒“大胃王”。");
                DrawCards(source, source.AwakenedSkills.Contains("big-eater") ? 2 : 1);
            }
            if (kind == SchoolCardKind.RollCall && source.CharacterId == "laoma") DrawCards(source, 2);
            if (kind == SchoolCardKind.RollCall && source.Equipment.GetValueOrDefault(EquipmentSlot.Book)?.Kind == SchoolCardKind.MistakeNotebook)
                DrawCards(source, 1);
            if (kind == SchoolCardKind.RollCall && !ignoresClothing && target.Equipment.GetValueOrDefault(EquipmentSlot.Clothing)?.Kind == SchoolCardKind.BlackStockings)
                DiscardRandomHandCard(source, "黑丝反制");
            if (kind == SchoolCardKind.RollCall && !ignoresClothing && target.CharacterId == "laohou")
                DiscardRandomHandCard(source, "喜美反制");
        }
        if (target.CharacterId == "citou") DrawCards(target, 1);
        Log.Add($"{target.Name}因{CardKindName(kind)}损失{amount}点绩点，剩余{target.Gpa}点。");
        if (target.Gpa <= 0) BeginDying(target, source?.PlayerId);
    }

    private void BeginDying(SchoolPlayer player, string? sourcePlayerId)
    {
        _dying = new DyingResolution
        {
            DyingPlayerId = player.PlayerId,
            SourcePlayerId = sourcePlayerId,
            ResponderPlayerIds = AliveOrderFrom(player.SeatIndex).Select(candidate => candidate.PlayerId).ToList()
        };
        Log.Add($"{player.Name}进入挂科边缘，需要胶丸救援。");
        PromptNextRescuer();
    }

    private void PromptNextRescuer()
    {
        if (_dying is null) return;
        var responder = FindPlayer(_dying.ResponderPlayerIds[_dying.ResponderIndex])!;
        var dying = FindPlayer(_dying.DyingPlayerId)!;
        var candidates = responder.Hand.Where(card => card.Kind == SchoolCardKind.Capsule).Select(card => card.Id).ToList();
        if (responder == dying && responder.Equipment.GetValueOrDefault(EquipmentSlot.Clothing)?.Kind == SchoolCardKind.SchoolUniform)
            candidates.AddRange(responder.Equipment.Values.Select(card => card.Id));
        Prompt = new SchoolPrompt(
            SchoolPromptKind.DyingRescue,
            responder.PlayerId,
            $"{dying.Name}处于挂科边缘（{dying.Gpa}），可使用胶丸救援或放弃。",
            _dying.SourcePlayerId,
            dying.PlayerId,
            RequiredCount: 1 - dying.Gpa,
            CandidateCardIds: candidates);
    }

    private static void HealDyingPlayer(SchoolPlayer player, int amount, string source)
    {
        player.Gpa += amount;
        _ = source;
    }

    private void EliminatePlayer(SchoolPlayer player, string? sourcePlayerId)
    {
        player.Alive = false;
        player.RoleRevealed = true;
        player.Gpa = 0;
        DiscardPile.AddRange(player.Hand);
        player.Hand.Clear();
        DiscardPile.AddRange(player.Equipment.Values);
        player.Equipment.Clear();
        DiscardPile.AddRange(player.DelayedCards);
        player.DelayedCards.Clear();
        DiscardPile.AddRange(player.SchoolBusCards);
        player.SchoolBusCards.Clear();
        Log.Add($"{player.Name}被劝退，身份是{RoleName(player.Role)}。");

        var source = FindPlayer(sourcePlayerId ?? string.Empty);
        if (source is not null && source.Alive && source != player)
        {
            var reward = 3 + (player.Role == SchoolRole.Truant ? 3 : 0);
            DrawCards(source, reward);
            Log.Add($"{source.Name}获得劝退奖励，摸{reward}张牌。");
        }
        CheckWinner();
    }

    private void CheckWinner()
    {
        var principal = Players.Single(player => player.Role == SchoolRole.Principal);
        var alive = Players.Where(player => player.Alive).ToList();
        var aliveGrinder = alive.SingleOrDefault(player => player.Role == SchoolRole.Grinder);
        if (!principal.Alive)
        {
            if (alive.Count == 1 && aliveGrinder is not null)
                FinishWithWinner("grinder", Players.Where(player => player.Role == SchoolRole.Grinder), "卷王最后存活并劝退校长。");
            else
                FinishWithWinner("truant", Players.Where(player => player.Role == SchoolRole.Truant), "校长被劝退。");
            return;
        }
        var truantsAlive = alive.Any(player => player.Role == SchoolRole.Truant);
        if (!truantsAlive && aliveGrinder is null)
        {
            FinishWithWinner("school", Players.Where(player => player.Role is SchoolRole.Principal or SchoolRole.Monitor), "所有逃课生与卷王均被劝退。");
        }
    }

    private void FinishWithWinner(string faction, IEnumerable<SchoolPlayer> winners, string reason)
    {
        Phase = SchoolPhase.Finished;
        Prompt = null;
        _pending = null;
        _dying = null;
        foreach (var player in Players) player.RoleRevealed = true;
        Winner = new SchoolWinner(faction, winners.Select(player => player.PlayerId).ToArray(), reason);
        Log.Add($"游戏结束：{reason}");
    }

    private void ContinueAfterInterruption()
    {
        if (Phase == SchoolPhase.Finished) return;
        switch (_pending?.Kind)
        {
            case ResolutionKind.RollCall:
                ContinueRollCall();
                break;
            case ResolutionKind.MassAttendance:
                ContinueMassAttendance();
                break;
            case ResolutionKind.Duel:
                CompletePendingResolution();
                break;
            case ResolutionKind.OpeningDamage:
                _pending = null;
                ContinueTurnOpening();
                break;
            default:
                CompletePendingResolution();
                break;
        }
    }

    private void CompletePendingResolution()
    {
        _pending = null;
        Prompt = null;
        if (Phase == SchoolPhase.Finished) return;
        if (!CurrentPlayer.Alive)
        {
            Phase = SchoolPhase.Preparation;
            FinishTurn();
        }
    }

    private void ApplyKnowledgeCardCharacterEffect(SchoolPlayer player, string? option)
    {
        if (player.CharacterId != "laohou") return;
        if (option == "hand_limit") player.HandLimitBonus++;
        else DrawCards(player, 1);
    }

    private SchoolActionResult ActivateHelp(SchoolPlayer player, IReadOnlyList<SchoolPlayer> targets)
    {
        if (!UseOnce(player, "help")) return SchoolActionResult.Fail("skill_already_used", "本回合已发动帮忙。");
        if (targets.Count is < 1 or > 2)
        {
            player.SkillsUsedThisTurn.Remove("help");
            return SchoolActionResult.Fail("target_count_invalid", "帮忙需要指定1至2名角色。");
        }
        foreach (var target in targets) DrawCards(target, 1);
        return SchoolActionResult.Ok("help_used");
    }

    private SchoolActionResult ActivateConversion(
        SchoolPlayer player,
        IReadOnlyList<SchoolPlayer> targets,
        IReadOnlyList<string> cardIds,
        string? option)
    {
        if (!UseOnce(player, "dagiao")) return SchoolActionResult.Fail("skill_already_used", "本回合已发动打胶。");
        if (cardIds.Count != 1)
        {
            player.SkillsUsedThisTurn.Remove("dagiao");
            return SchoolActionResult.Fail("skill_cost_invalid", "打胶需要选择1张手牌。");
        }
        var payment = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
        if (payment is null || (option == "capsule" ? !payment.IsRed : !payment.IsBlack))
        {
            player.SkillsUsedThisTurn.Remove("dagiao");
            return SchoolActionResult.Fail("skill_cost_invalid", "红牌可当胶丸，黑牌可当点名。");
        }
        if (option == "capsule")
        {
            if (player.Gpa >= player.MaxGpa)
            {
                player.SkillsUsedThisTurn.Remove("dagiao");
                return SchoolActionResult.Fail("gpa_full", "绩点已满。");
            }
            ConsumeToDiscard(player, payment);
            Heal(player, 1, "打胶");
            return SchoolActionResult.Ok("dagiao_capsule_used");
        }
        if (targets.Count != 1 || targets[0] == player || !IsInAttackRange(player.PlayerId, targets[0].PlayerId))
        {
            player.SkillsUsedThisTurn.Remove("dagiao");
            return SchoolActionResult.Fail("target_invalid", "请选择攻击范围内的一名其他角色。");
        }
        ConsumeToDiscard(player, payment);
        player.RollCallsUsedThisTurn++;
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.RollCall,
            SourcePlayerId = player.PlayerId,
            SourceCard = payment with { Kind = SchoolCardKind.RollCall, Name = "点名（打胶）" },
            TargetPlayerIds = [targets[0].PlayerId]
        };
        ContinueRollCall();
        return SchoolActionResult.Ok("dagiao_roll_call_used");
    }

    private SchoolActionResult ActivateHearthstone(SchoolPlayer player)
    {
        if (!UseOnce(player, "hearthstone")) return SchoolActionResult.Fail("skill_already_used", "本回合已发动炉石。");
        var count = player.MaxGpa;
        DrawCards(player, count);
        _pending = new PendingResolution { Kind = ResolutionKind.SkillDiscard };
        Prompt = new SchoolPrompt(
            SchoolPromptKind.Discard,
            player.PlayerId,
            $"炉石：请选择{count}张手牌弃置。",
            RequiredCount: count,
            CandidateCardIds: player.Hand.Select(card => card.Id).ToArray());
        return SchoolActionResult.Ok("hearthstone_used");
    }

    private SchoolActionResult ActivateWarmth(
        SchoolPlayer player,
        IReadOnlyList<SchoolPlayer> targets,
        IReadOnlyList<string> cardIds,
        string? option)
    {
        if (!UseOnce(player, "warmth")) return SchoolActionResult.Fail("skill_already_used", "本回合已送过温暖。");
        if (targets.Count != 1 || cardIds.Count != 1)
        {
            player.SkillsUsedThisTurn.Remove("warmth");
            return SchoolActionResult.Fail("skill_cost_invalid", "送温暖需要弃1张手牌并指定1名角色。");
        }
        var payment = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
        if (payment is null)
        {
            player.SkillsUsedThisTurn.Remove("warmth");
            return SchoolActionResult.Fail("card_not_in_hand", "弃置的牌不在手牌中。");
        }
        ConsumeToDiscard(player, payment);
        if (option == "heal") Heal(targets[0], 1, "送温暖");
        else DrawCards(targets[0], 2);
        return SchoolActionResult.Ok("warmth_used");
    }

    private SchoolActionResult ActivatePaperExchange(
        SchoolPlayer player,
        IReadOnlyList<SchoolPlayer> targets,
        IReadOnlyList<string> cardIds)
    {
        if (!UseOnce(player, "note")) return SchoolActionResult.Fail("skill_already_used", "本回合已传过纸条。");
        if (targets.Count != 1 || targets[0] == player || cardIds.Count != 1 || targets[0].Hand.Count == 0)
        {
            player.SkillsUsedThisTurn.Remove("note");
            return SchoolActionResult.Fail("skill_cost_invalid", "传纸条需要双方各有手牌，并由你选择1张手牌。");
        }
        var sourceCard = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
        if (sourceCard is null)
        {
            player.SkillsUsedThisTurn.Remove("note");
            return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在手牌中。");
        }
        _pending = new PendingResolution
        {
            Kind = ResolutionKind.PaperExchange,
            SourcePlayerId = player.PlayerId,
            CurrentTargetPlayerId = targets[0].PlayerId,
            PaymentCardId = sourceCard.Id
        };
        Prompt = new SchoolPrompt(
            SchoolPromptKind.PaperExchange,
            targets[0].PlayerId,
            $"{player.Name}向你传纸条，请选择1张手牌交换。",
            player.PlayerId,
            targets[0].PlayerId,
            CandidateCardIds: targets[0].Hand.Select(card => card.Id).ToArray());
        return SchoolActionResult.Ok("paper_exchange_started");
    }

    private SchoolActionResult ActivateClassInspection(SchoolPlayer player, IReadOnlyList<SchoolPlayer> targets)
    {
        if (!UseOnce(player, "inspection")) return SchoolActionResult.Fail("skill_already_used", "本回合已发动查岗。");
        if (targets.Count != 1 || targets[0] == player || targets[0].Hand.Count == 0)
        {
            player.SkillsUsedThisTurn.Remove("inspection");
            return SchoolActionResult.Fail("target_invalid", "查岗需要指定一名有手牌的其他角色。");
        }
        var revealed = targets[0].Hand[_random.Next(targets[0].Hand.Count)];
        Log.Add($"{targets[0].Name}展示了{revealed.Name}（{SuitName(revealed.Suit)}{revealed.Rank}）。");
        if (revealed.IsBlack) ConsumeToDiscard(targets[0], revealed);
        return SchoolActionResult.Ok("class_inspection_used");
    }

    private SchoolActionResult ActivateLockDoor(
        SchoolPlayer player,
        IReadOnlyList<SchoolPlayer> targets,
        IReadOnlyList<string> cardIds)
    {
        if (!UseOnce(player, "lock-door")) return SchoolActionResult.Fail("skill_already_used", "本回合已发动锁门。");
        if (targets.Count != 1 || targets[0] == player || cardIds.Count != 1)
        {
            player.SkillsUsedThisTurn.Remove("lock-door");
            return SchoolActionResult.Fail("skill_cost_invalid", "锁门需要弃1张牌并指定一名其他角色。");
        }
        var payment = player.Hand.FirstOrDefault(card => card.Id == cardIds[0]);
        if (payment is null)
        {
            player.SkillsUsedThisTurn.Remove("lock-door");
            return SchoolActionResult.Fail("card_not_in_hand", "选择的牌不在手牌中。");
        }
        ConsumeToDiscard(player, payment);
        targets[0].SkipActionNextTurn = true;
        return SchoolActionResult.Ok("door_locked");
    }

    private bool UseOnce(SchoolPlayer player, string skillId) => player.SkillsUsedThisTurn.Add(skillId);

    private void ConsumeToDiscard(SchoolPlayer player, SchoolCard card)
    {
        player.Hand.Remove(card);
        DiscardPile.Add(card);
    }

    private IReadOnlyList<string> TargetDiscardCandidates(SchoolPlayer player) =>
        player.Hand.Select(card => card.Id)
            .Concat(player.Equipment.Values.Select(card => card.Id))
            .ToArray();

    private bool TryDiscardOwnedCard(SchoolPlayer player, string cardId)
    {
        var handCard = player.Hand.FirstOrDefault(card => card.Id == cardId);
        if (handCard is not null)
        {
            ConsumeToDiscard(player, handCard);
            return true;
        }
        var equipment = player.Equipment.Values.FirstOrDefault(card => card.Id == cardId);
        if (equipment is null) return false;
        player.Equipment.Remove(equipment.EquipmentSlot!.Value);
        DiscardPile.Add(equipment);
        if (equipment.Kind == SchoolCardKind.ConvenienceStore) Heal(player, 1, "失去小卖部");
        if (equipment.Kind == SchoolCardKind.SchoolBus && player.SchoolBusCards.Count > 0)
        {
            player.Hand.AddRange(player.SchoolBusCards);
            player.SchoolBusCards.Clear();
        }
        return true;
    }

    private IReadOnlyList<SchoolPlayer> AliveOrderFrom(int seatIndex)
    {
        var result = new List<SchoolPlayer>();
        for (var offset = 0; offset < Players.Count; offset++)
        {
            var candidate = Players[(seatIndex + offset) % Players.Count];
            if (candidate.Alive) result.Add(candidate);
        }
        return result;
    }

    private static string CardKindName(SchoolCardKind kind) => kind switch
    {
        SchoolCardKind.RollCall => "点名",
        SchoolCardKind.Class => "上课",
        SchoolCardKind.MidtermExam => "期中考试",
        SchoolCardKind.BroadcastExercise => "广播操检查",
        SchoolCardKind.FinalExam => "期末考试",
        SchoolCardKind.Homework => "布置作业",
        SchoolCardKind.Combo => "连招",
        _ => kind.ToString()
    };

    private static string RoleName(SchoolRole role) => role switch
    {
        SchoolRole.Principal => "校长",
        SchoolRole.Monitor => "班长",
        SchoolRole.Truant => "逃课生",
        SchoolRole.Grinder => "卷王",
        _ => role.ToString()
    };

    private enum ResolutionKind
    {
        RollCall,
        MassAttendance,
        Duel,
        InspectionDiscard,
        OpenBook,
        OpeningDiscard,
        OpeningDamage,
        Homework,
        SkillDiscard,
        PaperExchange
    }

    private sealed class PendingResolution
    {
        public ResolutionKind Kind { get; init; }
        public string? SourcePlayerId { get; init; }
        public SchoolCard? SourceCard { get; set; }
        public List<string> TargetPlayerIds { get; init; } = [];
        public string? CurrentTargetPlayerId { get; set; }
        public string? DuelOtherPlayerId { get; set; }
        public string? PaymentCardId { get; init; }
        public bool Unavoidable { get; init; }
        public bool CanRedirectDuel { get; set; }
    }

    private sealed class DyingResolution
    {
        public required string DyingPlayerId { get; init; }
        public string? SourcePlayerId { get; init; }
        public List<string> ResponderPlayerIds { get; init; } = [];
        public int ResponderIndex { get; set; }
    }
}
