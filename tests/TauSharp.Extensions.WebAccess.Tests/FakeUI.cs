using System.Reflection;
using TauSharp.Extensibility;

namespace TauSharp.Extensions.WebAccess.Tests;

/// <summary>Answers dialogs from a list and keeps the notifications.</summary>
public class FakeUI : DispatchProxy
{
    Queue<string?> _answers = [];
    public List<string> Notifications { get; } = [];
    public bool AskedSecretly { get; private set; }

    public static (IExtensionUI UI, FakeUI Fake) Create(params string?[] answers)
    {
        var ui = Create<IExtensionUI, FakeUI>();
        var fake = (FakeUI)(object)ui;
        fake._answers = new(answers);
        return (ui, fake);
    }

    protected override object? Invoke(MethodInfo? method, object?[]? args)
    {
        switch (method!.Name)
        {
            case nameof(IExtensionUI.SelectAsync): return Task.FromResult(_answers.Dequeue());
            case nameof(IExtensionUI.InputAsync): AskedSecretly = (bool)args![3]!; return Task.FromResult(_answers.Dequeue());
            case nameof(IExtensionUI.Notify): Notifications.Add((string)args![0]!); return null;
            default: return method.ReturnType.IsValueType && method.ReturnType != typeof(void) ? Activator.CreateInstance(method.ReturnType) : null;
        }
    }
}
