using System.Numerics;
using Dalamud.Bindings.ImGui;

namespace RoundTableStudio;

// Step 17: the panel in the studio. Colors on top, the shot in pages of one height below, so that the
// buttons under them stay where they are. Every change still goes through FromPanel, as before.
public sealed partial class Plugin
{
    private static readonly Dictionary<byte, Vector4> Swatches = new()
    {
        [47] = new(0, 0, 0, 1), [46] = new(1, 1, 1, 1), [44] = new(0.5f, 0.5f, 0.5f, 1),
        [45] = new(1, 0, 0, 1), [48] = new(0, 1, 0, 1), [56] = new(0, 0, 1, 1),
    };

    // What is being dragged to, until the game shows it.
    private float? distanceDraft, magnificationDraft, opacityDraft, lightDraft;

    private void DrawColors(Capture run)
    {
        var size = new Vector2(46, 30);
        foreach (var (label, id) in Stage.Colors)
        {
            if (!run.SupportsColor(id)) continue;
            if (id != Stage.Colors[0].Id) ImGui.SameLine(0, 12);
            ImGui.PushID(id);
            ImGui.BeginGroup();
            if (ImGui.ColorButton("###color", Swatches[id], ImGuiColorEditFlags.NoTooltip | ImGuiColorEditFlags.NoDragDrop, size)) FromPanel(() => Color(run, id));
            var (from, to) = (ImGui.GetItemRectMin(), ImGui.GetItemRectMax());
            bool current = selectedColor == id;
            ImGui.GetWindowDrawList().AddRect(from - Vector2.One, to + Vector2.One,
                ImGui.GetColorU32(current ? ImGuiCol.CheckMark : ImGuiCol.Border), 3, ImDrawFlags.None, current ? 3 : 1);
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + (size.X - ImGui.CalcTextSize(label).X) / 2);
            if (current) ImGui.TextUnformatted(label); else ImGui.TextDisabled(label);
            ImGui.EndGroup();
            ImGui.PopID();
        }
    }

    private static bool Slide(string label, float live, float least, float most, string format, ref float? draft, ImGuiSliderFlags flags = ImGuiSliderFlags.None)
    {
        float value = draft ?? live;
        ImGui.SetNextItemWidth(230);
        bool changed = ImGui.SliderFloat(label, ref value, least, most, format, flags | ImGuiSliderFlags.AlwaysClamp);
        if (changed) draft = value;
        return changed;
    }

    // After what goes with the slider: the dragged value is needed until then.
    private static void EndSlide(ref float? draft, string hint)
    {
        if (!ImGui.IsItemActive()) draft = null;
        if (ImGui.IsItemHovered()) ImGui.SetTooltip(hint + "\n按住 Ctrl 点一下可以直接输入数字。");
    }

    private void DrawShot(Capture run)
    {
        if (ImGui.BeginChild("##shot", new Vector2(450, ImGui.GetFrameHeightWithSpacing() * 10.5f), true, ImGuiWindowFlags.None) &&
            ImGui.BeginTabBar("##shotPages"))
        {
            ImGui.PushTextWrapPos(0);
            if (ImGui.BeginTabItem("镜头")) { DrawCameraPage(run); ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("角色")) { DrawActorPage(run); ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("灯光")) { DrawLightPage(run); ImGui.EndTabItem(); }
            if (ImGui.BeginTabItem("高级")) { DrawAdvancedPage(); ImGui.EndTabItem(); }
            ImGui.PopTextWrapPos();
            ImGui.EndTabBar();
        }
        ImGui.EndChild();
    }

    private void DrawCameraPage(Capture run)
    {
        ImGui.BeginDisabled(!shownFreecam.HasValue);
        var enableFreecam = shownFreecam != true;
        if (ImGui.Button(enableFreecam ? "开启自由镜头" : "关闭自由镜头"))
            FromPanel(() =>
            {
                RequireShooting(run);
                var opening = enableFreecam && freecam.Read() == false;
                if (opening)
                {
                    // A free camera brings its own limits. Return the world camera to
                    // its baseline before those are put in place.
                    if (camera.Enabled || camera.HasDistance) resumeDistance = CameraDistance.Read()?.Current;
                    resumeFoV = focus.Applied ?? resumeFoV;
                    resumeExtendedRange |= camera.Enabled;
                    camera.Restore();
                    focus.Restore();
                }
                setPitchOnEntry = true;
                freecamSeen = Environment.TickCount64;
                freecam.Set(enableFreecam);
                // The free camera has its own limits, which it replaces when it closes.
                if (opening && resumeFoV is { } angle) focus.Set(angle);
                cameraNotice = "";
                nextTick = 0;
            });
        ImGui.EndDisabled();
        ImGui.SameLine();
        ImGui.BeginDisabled(shownFoV == null);
        if (ImGui.Button("垂直俯视")) FromPanel(() =>
        {
            RequireShooting(run);
            cameraNotice = "";
            var free = freecam.Read() == true;
            if (!free && !camera.PitchEnabled) camera.EnablePitch();
            focus.LookStraightDown(free);
        });
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("把镜头转到正下方。普通镜头和自由镜头都可用。");
        ImGui.SameLine();
        if (ImGui.Button("还原镜头")) FromPanel(() =>
        {
            RequireShooting(run);
            cameraNotice = "";
            focus.Restore();
            if (freecam.Read() != true)
            {
                ForgetSavedShot();
                camera.RestoreDistance();
            }
            nextTick = 0;
        });
        if (ImGui.IsItemHovered()) ImGui.SetTooltip("放大倍数和镜头距离回到调整之前。自由镜头里只还原放大倍数。");
        ImGui.EndDisabled();
        if (!shownFreecam.HasValue)
            ImGui.TextDisabled(config.UseCammy ? "自由镜头需要启用 Cammy 2.1.1.2" : freecam.Own.Problem ?? "");
        if (freecam.Own.Active)
        {
            var free = freecam.Own;
            ImGui.TextWrapped($"移动键飞行，跳跃键上升，Shift 加速，滚轮调速度（{free.Speed:0.0#} 倍）");
            if (ImGui.Button("角色居中")) FromPanel(() =>
            {
                RequireShooting(run);
                cameraNotice = objects.LocalPlayer is { } actor && free.Center(actor.Position) ? ""
                    : "没有移动：镜头要高过角色并朝下看。可以先点「垂直俯视」。";
            });
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("平移镜头，让角色脚下正好在画面正中央，高度和朝向不变。\n俯视时，之后转动镜头或升降也保持居中，水平飞走后取消。\n特效放在「脚下」时，画面中心就是特效的中心。");
            ImGui.SameLine();
            var stay = free.Locked;
            if (ImGui.Checkbox("锁定镜头，让角色走动", ref stay)) FromPanel(() => free.SetLocked(stay));
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("镜头停在原地，按键重新控制角色。也可以按「由近到远选中敌人」键（默认 Tab）切换。");
        }
        if (shownCamera is { } range)
        {
            if (Slide("镜头距离", range.Current, range.Minimum, Math.Max(CameraDistance.ExtendedMaximum, range.Maximum), "%.1f", ref distanceDraft))
            {
                float distance = distanceDraft!.Value;
                FromCameraPanel(run, () =>
                {
                    if (distance > CameraDistance.Read()?.Maximum) camera.Enable();
                    camera.SetDistance(distance);
                });
            }
            EndSlide(ref distanceDraft, "太远时有些特效会缺一部分，不够大时先用放大。");
            if (range.Maximum < CameraDistance.ExtendedMaximum)
            {
                ImGui.SameLine();
                if (ImGui.SmallButton("滚轮也放宽")) FromCameraPanel(run, camera.Enable);
                if (ImGui.IsItemHovered()) ImGui.SetTooltip($"现在滚轮最远拉到 {range.Maximum:0.#}，点一下放宽到 100。");
            }
        }
        DrawFocus(run);
        if (cameraNotice.Length != 0) ImGui.TextWrapped(cameraNotice);
    }

    private void DrawFocus(Capture run)
    {
        if (shownFoV is not { } live) return;
        void Apply(float value) => FromPanel(() =>
        {
            RequireShooting(run);
            cameraNotice = "";
            try { Magnify(value); }
            catch (InvalidOperationException e) { cameraNotice = e.Message; }
            nextTick = 0;
        });
        float now = focus.Magnification(live);
        if (Slide("放大", now, 1, 8, "%.2f 倍", ref magnificationDraft, ImGuiSliderFlags.Logarithmic)) Apply(magnificationDraft!.Value);
        EndSlide(ref magnificationDraft, $"像换长焦镜头：只放大画面，镜头不动。现在视角 {live.Current * 180 / MathF.PI:0.0}°。");
        foreach (int times in new[] { 1, 2, 4 })
        {
            ImGui.SameLine();
            if (ImGui.SmallButton($"{times}×")) Apply(times);
        }
        ImGui.BeginDisabled(shownFreecam == true);
        ImGui.Checkbox("放大时同时拉远镜头（特效大小不变）", ref keepFraming);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("不勾选：只放大画面，镜头位置不变。\n勾选：放大的同时把镜头拉远，特效大小不变、透视变小。自由镜头里不可用。\n有的特效在镜头太远时会缺少一部分，请先对比远近两个机位。");
    }

    private void HideNameplate(Capture run) => nameplate.Hide(Character, localMap != null ? () => CanShootInLocalMap(run) : null);

    private void DrawActorPage(Capture run)
    {
        if (shownOpacity is { } visible)
        {
            bool gone = nameplate.Hidden && visible <= ActorOpacity.RecordingAlpha + 0.005f;
            if (ImGui.Button(gone ? "恢复角色和名牌###vanish" : "隐去角色和名牌###vanish")) FromPanel(() =>
            {
                RequireShooting(run);
                if (gone) { opacity.Restore(Character); nameplate.Restore(); }
                else { opacity.Apply(Character); HideNameplate(run); }
                nextTick = 0;
            });
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("只录特效时用。角色淡到几乎看不见，名字、称号和职业图标一起隐藏。退棚自动恢复。");
            if (Slide("透明度", visible, ActorOpacity.RecordingAlpha, 1, "%.2f", ref opacityDraft))
            {
                float wanted = opacityDraft!.Value;
                FromPanel(() => { RequireShooting(run); opacity.Apply(Character, wanted); nextTick = 0; });
            }
            EndSlide(ref opacityDraft, "1 是完全可见，0.01 几乎看不见。");
        }
        var hidePlate = nameplate.Hidden;
        if (ImGui.Checkbox("隐藏本人头顶名牌", ref hidePlate))
            FromPanel(() =>
            {
                RequireShooting(run);
                if (hidePlate) HideNameplate(run);
                else nameplate.Restore();
            });
        if (shownPosition is { } position)
        {
            ImGui.TextUnformatted($"当前位置　{position.X:0.00}，{position.Y:0.00}，{position.Z:0.00}");
            ImGui.InputFloat3("目标 X / Y / Z", ref requestedPosition);
            if (ImGui.Button("调整站位")) FromPanel(() =>
            {
                RequireShooting(run);
                positionOnEntry = false;
                if (localMap is { } capture)
                    travel.MoveWithinLocalMap(capture.Host, capture.Territory, capture.Layout, requestedPosition);
                else travel.MoveWithinStudio(run.Inn, run.Character, requestedPosition);
                status = "已应用站位。";
            });
            if (localMap == null)
            {
                ImGui.SameLine();
                if (ImGui.Button("记住当前站位")) FromPanel(() =>
                {
                    RequireStudio(run);
                    if (objects.LocalPlayer is not { } actor) return;
                    entryPosition = requestedPosition = actor.Position;
                    config.UseSpawn = true;
                    SavePosition();
                    status = "下次进棚将回到这个站位。";
                });
            }
        }
        if (ImGui.TreeNode("替换目标模型"))
        {
            ImGui.TextUnformatted("当前目标　" + (shownTarget ?? "请在游戏中选中角色，可选本人"));
            bossModels ??= BossModelCatalog.Read(data);
            if (bossModels.Count != 0 && ImGui.BeginCombo("怪物 / Boss", bossModels.FirstOrDefault(m => m.ModelId == requestedModel).Name ?? "选择模型"))
            {
                foreach (var boss in bossModels)
                    if (ImGui.Selectable($"{boss.Name}###{boss.ModelId}", boss.ModelId == requestedModel)) requestedModel = boss.ModelId;
                ImGui.EndCombo();
            }
            ImGui.SetNextItemWidth(130);
            ImGui.InputInt("模型编号", ref requestedModel);
            if (ImGui.IsItemHovered()) ImGui.SetTooltip("也可直接输入 ModelChara 表中的行号。");
            ImGui.BeginDisabled(shownTarget == null || requestedModel <= 0 || targetModel.IsRedrawing);
            if (ImGui.Button("替换当前目标"))
            {
                int id = requestedModel;
                FromPanel(() =>
                {
                    RequireShooting(run);
                    targetModel.Apply(id, localMap != null);
                    nextTick = 0;
                });
            }
            ImGui.EndDisabled();
            if (targetModel.IsActive)
            {
                ImGui.SameLine();
                if (ImGui.Button("还原目标模型"))
                    FromPanel(() => { RequireShooting(run); targetModel.Restore(); nextTick = 0; });
                ImGui.TextUnformatted("已替换　" + targetModel.OriginalTargetName);
            }
            ImGui.TreePop();
        }
    }

    private void DrawLightPage(Capture run)
    {
        if (localMap == null)
        {
            var neutral = config.NeutralLamps;
            if (ImGui.Checkbox("中性白光（场景灯改为白色）", ref neutral)) FromPanel(() =>
            {
                RequireStudio(run);
                ReportLamps(neutral ? "开启中性白光之前" : "关闭中性白光之前");
                config.NeutralLamps = neutral;
                Save();
                if (neutral) NeutralizeLamps(run);
                else
                {
                    run.RestoreLegacyLamps(Stage.LegacyLamps, Stage.ReadLegacyLamp, Stage.RestoreLegacyLamp, Save);
                    Stage.RestoreLayoutLamps();
                }
                ReportLamps(neutral ? "开启中性白光之后" : "关闭中性白光之后");
                lampReportAt = Environment.TickCount64 + 3000;
            });
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("把场地原有的彩色灯（包括中央的青绿色顶灯）临时改成同样亮度的白光，退棚后恢复。\n会影响受灯光照亮的特效颜色，录制前后请保持同一设置。");
        }
        if (shownLight is { } level)
        {
            Slide("角色照明", level, 0, 100, "%.0f", ref lightDraft);
            // Written to the game's settings: once, when it is let go.
            if (ImGui.IsItemDeactivatedAfterEdit() && lightDraft is { } wanted) FromPanel(() => SetLight(run, (uint)MathF.Round(wanted)));
            EndSlide(ref lightDraft, "游戏系统设置里的角色照明，退棚恢复原来的值。");
            ImGui.SameLine();
            if (ImGui.SmallButton("还原照明")) FromPanel(() => SetLight(run, null));
        }
        ImGui.TextDisabled("环境音和环境光在进棚前的「进棚设置」里。");
    }

    private void DrawAdvancedPage()
    {
        ImGui.BeginDisabled(shownFreecam == true);
        var cammy = config.UseCammy;
        if (ImGui.Checkbox("改用 Cammy 的自由镜头", ref cammy)) FromPanel(() => { config.UseCammy = cammy; Save(); nextTick = 0; });
        ImGui.EndDisabled();
        var legacy = config.ShowLegacyCapture;
        if (ImGui.Checkbox("显示旧的拍摄按钮（拍角色技能 / 拍地面预览）", ref legacy)) { config.ShowLegacyCapture = legacy; Save(); }
        ImGui.BeginDisabled(config.Pending == null);
        if (ImGui.Button("打开 Hyperborea")) FromPanel(Hyper);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled)) ImGui.SetTooltip("进退棚用的插件。平时不用管它，进不去或退不出时再打开。");
    }
}
