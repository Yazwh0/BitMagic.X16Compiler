using BitMagic.Common;
using BitMagic.Compiler.Exceptions;
using Newtonsoft.Json;
using System.Collections.Generic;
using System.Linq;

namespace BitMagic.Compiler;

public class Procedure : IScope
{
    [JsonProperty]
    public string Name { get; }
    [JsonProperty]
    public Variables Variables { get; }

    IVariables IScope.Variables => Variables;

    [JsonProperty]
    public List<IOutputData> Data { get; set; } = new List<IOutputData>();

    [JsonIgnore]
    public Procedure Parent { get; }

    [JsonIgnore]
    private Dictionary<string, Procedure> _procedures = new Dictionary<string, Procedure>();

    [JsonProperty]
    public bool Anonymous { get; }

    // Set by `.entry`, which can only be used once per procedure.
    [JsonIgnore]
    public bool HasEntry { get; set; }

    // The CPU's settings it's called with and returns with. From the .proc, so null if it isn't one.
    [JsonIgnore]
    internal RoutineSettings Routine { get; private set; }

    private CpuSettingsState _settings;

    // The CPU's settings where the code has got to. A procedure starts with its own whatever was before it, as it could be
    // called from anywhere.
    internal CpuSettingsState SettingsFor(ICpu cpu) => _settings ??= new CpuSettingsState(CpuSettings.Default(cpu.Settings));

    internal void StartRoutine(RoutineSettings routine)
    {
        Routine ??= routine;
        _settings = new CpuSettingsState(Routine.Entry);
    }

    [JsonProperty]
    public int? StartAddress => Data.FirstOrDefault()?.Address ?? null;
    public int? EndAddress {
        get {
            var line = Data.LastOrDefault();

            if (line == null)
                return null;

            return line.Address + line.Data.Length - 1;
        }
    }

    [JsonIgnore]
    public Scope Scope { get; }

    public Procedure(Scope scope, string name, bool anonymous, Procedure parent)
    {
        Name = name;
        Variables = anonymous ? scope.Variables : new Variables(scope.Variables, name);
        Parent = parent;
        Anonymous = anonymous;
        Scope = scope;
    }
    public Procedure(string name, Procedure parent)
    {
        Name = name;
        Variables =  new Variables(parent.Variables, name);
        Parent = parent;
        Anonymous = false;
        Scope = parent.Scope;
    }

    public void AddData(IOutputData line)
    {
        Data.Add(line);
    }

    public Procedure GetProcedure(string name, int address) => GetProcedure(name, address, Visibility.Public, null);

    // A procedure that's reopened keeps the visibility it was given first; asking for a different one is an error.
    public Procedure GetProcedure(string name, int address, Visibility visibility, SourceFilePosition source)
    {
        if (!_procedures.ContainsKey(name))
        {
            var proc = new Procedure(name, this);
            proc.Variables.Visibility = visibility;
            _procedures.Add(name, proc);
            Variables.SetValue(name, address, VariableDataType.ProcStart, false, position: source, visibility: visibility);
        }
        else if (_procedures[name].Variables.Visibility != visibility && visibility == Visibility.Private)
        {
            throw new GeneralCompilerException(source, $"Procedure '{name}' is already public, it can't be reopened as private.");
        }

        return _procedures[name];
    }

    public Procedure GetProcedure(string name, int address, Scope scope)
    {
        if (!_procedures.ContainsKey(name))
        {
            var proc = new Procedure(scope, name, true, this);
            _procedures.Add(name, proc);
            Variables.SetValue(name, address, VariableDataType.ProcStart, false);
        }

        return _procedures[name];
    }

    internal void Write(IWriter writer)
    {
        foreach (var d in Data)
        {
            try
            {
                writer.Add(d.Data, d.Address, d.DebugData);
            }
            catch (FileWriterOverlapException e)
            {
                throw new CompilerOutputOverlapException(d, e.Message);
            }
        }

        foreach(var p in _procedures.Values)
        {
            p.Write(writer);
        }
    }

    public void Relocate(int delta)
    {
        foreach (var data in Data)
        {
            data.Address += delta;
        }

        foreach (var p in _procedures.Values)
        {
            p.Relocate(delta);
        }
    }

    public IEnumerable<Procedure> Procedures => _procedures.Values;

    /// <summary>
    /// Whether this procedure, or one inside it, has any data. A segment's default procedure often has none of its
    /// own when all the code is in .proc blocks, so checking Data alone misses it.
    /// </summary>
    public bool HasData => Data.Count > 0 || _procedures.Values.Any(p => p.HasData);

    IScope IScope.Parent => Parent;
    bool IScope.Anonymous => Anonymous;
}
