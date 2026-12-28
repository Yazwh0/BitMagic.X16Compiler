using BitMagic.Common;
using System.Collections.Generic;

namespace BitMagic.Compiler;

public enum DebugActionType
{
    DebugLoad,
    Exception,
    CaptureVideo,
    Log
}

public enum CaptureVideoCommand
{
    Start,  // start recording, to Filename or the launch config's path
    Stop,   // finish the recording
    Call    // on a routine's first line: record until that call returns
}

public interface IDebugAction
{
    public IDebugAction NextAction { get; }
    public void PushAction(IDebugAction action);
    public DebugActionType DebugActionType { get; }
}

public class DebugActionManager
{
    public Dictionary<uint, IDebugAction> DebugActions { get; } = new();
    private uint Id { get; set; } = 1;
    public uint CreateDebugLoadAction(uint? actionId, string filename, int address) =>
        Process(new DebugLoadAction() { Filename = filename, Address = address }, actionId);
    public uint CreateExceptionAction(uint? actionId, DebugMessage message) =>
        Process(new ExceptionAction() { Message = message }, actionId);
    public uint CreateLogAction(uint? actionId, DebugMessage message) =>
        Process(new LogAction() { Message = message }, actionId);
    public uint CreateCaptureVideoAction(uint? actionId, CaptureVideoCommand command, string filename) =>
        Process(new CaptureVideoAction() { Command = command, Filename = filename }, actionId);

    private uint Process(IDebugAction action, uint? actionId)
    {
        if (actionId != null)
        {
            var currentAction = DebugActions[actionId.Value];
            currentAction.PushAction(action);
            return actionId.Value;
        }

        // There's only room for so many with the code. Every build in a session adds its own, so the oldest are long gone
        var id = Id;
        Id = id == DebugConstants.DebugActionMask ? 1 : id + 1;
        DebugActions[id] = action;
        return id;
    }

    public IDebugAction GetAction(uint id)
    {
        if (DebugActions.TryGetValue(id, out var value))
            return value;

        return null;
    }
}

public abstract class DebugActionBase : IDebugAction
{
    public IDebugAction NextAction { get; private set; }
    public abstract DebugActionType DebugActionType { get; }

    public void PushAction(IDebugAction action)
    {
        if (NextAction != null)
            NextAction.PushAction(action);
        else
            NextAction = action;
    }
}

public class DebugLoadAction : DebugActionBase
{
    public string Filename { get; internal set; }
    public int Address { get; internal set; }
    public override DebugActionType DebugActionType => DebugActionType.DebugLoad;
}

public class ExceptionAction : DebugActionBase
{
    public DebugMessage Message { get; internal set; } // null if it wasn't given one
    public override DebugActionType DebugActionType => DebugActionType.Exception;
}

public class LogAction : DebugActionBase
{
    public DebugMessage Message { get; internal set; }
    public override DebugActionType DebugActionType => DebugActionType.Log;
}

/// <summary>
/// What .log and .exception show, worked out by the debugger when the line is reached.
/// </summary>
/// <param name="Text">A message with {expressions} in it, as for a logpoint, or a single expression.</param>
/// <param name="IsExpression">Text is an expression, shown with its value.</param>
/// <param name="Variables">The names that can be seen from where the directive is.</param>
public record DebugMessage(string Text, bool IsExpression, Variables Variables);

public class CaptureVideoAction : DebugActionBase
{
    public CaptureVideoCommand Command { get; internal set; }
    public string Filename { get; internal set; } // null to use the launch config's path
    public override DebugActionType DebugActionType => DebugActionType.CaptureVideo;
}
