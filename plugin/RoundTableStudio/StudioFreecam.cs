using System.Reflection;
using Dalamud.Game.Command;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;

namespace RoundTableStudio;

// The studio's own free camera, or Cammy's when the user prefers that.
internal sealed class StudioFreecam(IDalamudPluginInterface pi, ICommandManager commands, Func<bool> canControl,
    GameFreecam own, Func<bool> preferCammy) : IDisposable
{
    private static readonly Guid SupportedModule = new("c5e1ec35-d159-42f4-b569-4be32745f145");
    private IReadOnlyCommandInfo? registration;
    private Func<bool>? enabled;
    private bool cammyOwned;
    public bool Owned => own.Active || cammyOwned;
    internal GameFreecam Own => own;

    // Whether any free camera is on. Null when the chosen one cannot be used.
    public bool? Read()
    {
        if (own.Active) return true;
        var cammy = ReadCammy();
        return cammy == true ? true : preferCammy() ? cammy : own.Problem == null ? false : null;
    }

    // Once a frame, before anything else looks at the camera.
    public void Fly(Func<bool> still, float seconds)
    {
        if (!own.Active) return;
        if (ReadCammy() == true) own.Close(giveBack: false);
        else if (!canControl()) own.Close();
        else own.Fly(still(), seconds);
    }

    public void Dispose() => own.Dispose();

    // Called from the framework thread, including when the UI window is closed.
    // The registered command identifies its actual loaded owner. Discard old
    // ownership if that registration disappears or is replaced by a reload.
    private bool? ReadCammy()
    {
        if (!commands.Commands.TryGetValue("/cammy", out var active))
        {
            ForgetCammy();
            return null;
        }
        if (!ReferenceEquals(active, registration))
        {
            ForgetCammy();
            var assembly = active.Handler.Method.Module.Assembly;
            if (assembly.GetName().Name == "Cammy" && assembly.ManifestModule.ModuleVersionId == SupportedModule
                && pi.GetPlugin(assembly) is { InternalName: "Cammy", IsLoaded: true })
            {
                enabled = assembly.GetType("Cammy.FreeCam")?.GetProperty("Enabled", BindingFlags.Public | BindingFlags.Static)
                    ?.GetMethod?.CreateDelegate<Func<bool>>();
                if (enabled != null) registration = active;
            }
        }
        bool? value;
        try { value = enabled?.Invoke(); }
        catch (TypeInitializationException) { ForgetCammy(); return null; }
        if (value != true) cammyOwned = false;
        return value;
    }

    public void Set(bool requested)
    {
        if (!canControl()) throw new InvalidOperationException("请在当前拍摄场景的普通视角下使用自由镜头。");
        if (!requested && own.Active) own.Close();
        else if (requested && !preferCammy() && ReadCammy() != true) own.Open();
        else Change(requested);
    }

    private void Change(bool requested)
    {
        var current = ReadCammy() ?? throw new InvalidOperationException("未找到可读取状态的 Cammy 2.1.1.2。");
        if (current == requested) return;
        var before = registration;
        if (!commands.ProcessCommand("/cammy freecam") || ReadCammy() != requested || !ReferenceEquals(registration, before))
            throw new InvalidOperationException("Cammy 没有确认切换，自由镜头状态请以面板读数为准。");
        cammyOwned = requested;
    }

    public void Observe()
    {
        if (!cammyOwned) return;
        if (canControl()) ReadCammy();
        else ForgetCammy();
    }

    public void Restore(bool releaseOwned = false)
    {
        own.Close();
        if (cammyOwned && (releaseOwned || canControl()))
        {
            var current = ReadCammy();
            // A newly registered Cammy may already have its own camera.
            if (cammyOwned && current == true) Change(false);
        }
        Forget();
    }

    public void Forget()
    {
        own.Close();
        ForgetCammy();
    }

    private void ForgetCammy()
    {
        cammyOwned = false;
        registration = null;
        enabled = null;
    }
}
