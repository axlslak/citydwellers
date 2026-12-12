using System;
using System.Diagnostics;
using System.Reflection;
using System.Threading;
using AOSharp.Clientless;
using CityDwellers.Shared;

// Lives in the client AppDomain. Read the game's state on the caller's thread:
// no update callback, log parsing, chat traffic or response from the server needed.
public sealed class ConnectionProbe : MarshalByRefObject
{
    private const BindingFlags Fields = BindingFlags.Instance | BindingFlags.NonPublic;
    private static readonly FieldInfo Session = typeof(Client).GetField("_netSession",
        BindingFlags.Static | BindingFlags.NonPublic);
    private static readonly FieldInfo Machine = Session?.FieldType.GetField("_stateMachine", Fields);
    private static readonly PropertyInfo State = Machine?.FieldType.GetProperty("State");

    public override object InitializeLifetimeService() => null;

    public string Read()
    {
        object session = Session?.GetValue(null);
        if (Session != null && session == null) return "Starting";
        if (Client.InPlay) return "InPlay";
        // Stage detail is optional. Public InPlay remains authoritative if
        // another SDK revision changes the internal state machine layout.
        object machine = session == null ? null : Machine?.GetValue(session);
        return machine == null ? "Offline" : State?.GetValue(machine)?.ToString() ?? "Offline";
    }
}

// One stable owner handle per login, even when its child AppDomain changes.
// Persistent services replace only a stalled child. A one-shot operation must
// finish through its owner instead: never replay a flip or a paid buff request.
internal sealed class SupervisedClient
{
    private const int SampleMs = 5000;
    private const int StallSeconds = 90;
    private readonly object _gate = new object();
    private readonly string _service, _character, _plugin;
    private readonly Func<ClientDomain> _create;
    private readonly Func<bool> _stopping;
    private readonly bool _oneShot;
    private readonly Stopwatch _age = new Stopwatch();
    private ClientDomain _domain;
    private ConnectionProbe _probe;
    private System.Threading.Timer _timer;
    private volatile bool _closed, _expired, _inPlay;
    private string _stage;
    private bool _replace, _recovering;
    private readonly Stopwatch _lastWarning = new Stopwatch();

    internal SupervisedClient(string service, string character, string plugin,
        Func<ClientDomain> create, Func<bool> stopping, bool oneShot = false)
    {
        _service = service;
        _character = character;
        _plugin = plugin;
        _create = create;
        _stopping = stopping;
        _oneShot = oneShot;
    }

    internal bool Expired => _expired;
    internal bool InPlay => _inPlay;
    private bool Stopping => _closed || _stopping();

    // The owner retains this handle before preparation, including on failure.
    internal void Prepare()
    {
        _domain = _create();
        ClientDomainLifetime.Track(_domain, _character);
        _domain.LoadPlugin(_plugin);
        _probe = ClientDomainLifetime.AttachProbe(_domain);
    }

    internal void Start()
    {
        lock (_gate)
        {
            if (Stopping) return;
            _timer = new System.Threading.Timer(Check, null, SampleMs, SampleMs);
            StartAttempt();
        }
    }

    private void StartAttempt()
    {
        _stage = "Starting";
        _age.Restart();
        var attempt = _domain;
        // Start can itself block in DNS before the first TCP callback. Don't
        // trap the owner thread (including its timeout and shutdown paths).
        var starter = new Thread(() =>
        {
            try
            {
                if (!Stopping) attempt.Start();
            }
            catch (Exception ex)
            {
                lock (_gate)
                {
                    if (_closed || attempt != _domain) return;
                    Report("Start failed: " + ex.GetType().Name);
                    if (_oneShot) _expired = true;
                }
            }
        }) { IsBackground = true, Name = "AO login " + _character };
        starter.Start();
    }

    private string ReadStage()
    {
        try { return _probe.Read(); }
        catch (AppDomainUnloadedException) { return "Unloaded"; }
    }

    private void Check(object unused)
    {
        if (_closed || !Monitor.TryEnter(_gate)) return;
        try
        {
            if (Stopping || _expired) return;
            if (!_replace)
            {
                string stage = ReadStage();
                _inPlay = stage == "InPlay";
                if (stage != _stage)
                {
                    _stage = stage;
                    _age.Restart();
                    if (_inPlay && _recovering)
                    {
                        Report("back InPlay");
                        _recovering = false;
                    }
                }
                if (_inPlay || _age.Elapsed.TotalSeconds < StallSeconds) return;
                // Recheck immediately before committing to retire this attempt.
                if (Stopping || ReadStage() != stage)
                {
                    _age.Restart();
                    return;
                }
                Report("stalled in " + stage + " for " + (int)_age.Elapsed.TotalSeconds +
                    "s; " + (_oneShot ? "returning failure to owner" : "replacing this client only"));
                if (_oneShot)
                {
                    _expired = true;
                    return;
                }
                _replace = _recovering = true;
            }

            string error;
            if (!Retire(out error))
            {
                Warn(error + " Retaining ownership; cleanup will retry.");
                return;
            }
            if (Stopping) return;
            Prepare();
            if (Stopping) return;
            ManagerMemory.Current.WaitForAoLoginAdmission(_service, _character);
            if (Stopping) return;
            StartAttempt();
            _replace = false;
        }
        catch (Exception ex)
        {
            if (!_closed) Warn("watchdog " + (_replace ? "recovery" : "probe") +
                " failed: " + ex.GetType().Name + "; will retry");
        }
        finally { Monitor.Exit(_gate); }
    }

    private bool Retire(out string error)
    {
        if (!ClientDomainLifetime.TryUnload(_domain, out error)) return false;
        _domain = null;
        _probe = null;
        _inPlay = false;
        return true;
    }

    internal bool TryUnload(out string error)
    {
        _closed = true;
        lock (_gate)
        {
            _timer?.Dispose();
            _timer = null;
            return Retire(out error);
        }
    }

    internal void Unload()
    {
        string error;
        if (!TryUnload(out error)) throw new InvalidOperationException(error);
    }

    private void Warn(string message)
    {
        if (_lastWarning.IsRunning && _lastWarning.Elapsed.TotalMinutes < 1) return;
        _lastWarning.Restart();
        Report(message);
    }

    private void Report(string message)
    {
        Console.WriteLine("[Connection] " + _service + " " + _character + ": " + message);
    }
}
