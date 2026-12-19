using Microsoft.Extensions.DependencyInjection;
using SchemaNode.Enum.Workflow;
using SchemaNode.Node;
using SchemaNode.Property.Core;
using SchemaNode.Runtime;
using SchemaNode.Utility;
using SchemaNode.Workflow;
using System.Collections.Concurrent;
using System.Reactive;
using System.Reactive.Subjects;
using System.Reflection;
using System.Text.Json.Nodes;
using static SchemaNode.Utility.Constant;

namespace SchemaNode.Context;

/// <summary>
/// The workflow context
/// </summary>
public class WorkflowContext: SchemaContext
{
    #region Private Fields
    private WorkflowContext? _root;
    private BaseWorkflow? _workflow;
    private readonly IServiceScope _scope;
    private readonly IWorkflowScheduler _scheduler;
    private readonly ConcurrentDictionary<string, WorkflowState> _states = [];
    private readonly CancellationTokenSource _lifetime = new();
    private IValueAccess[]? _args = null;
    private Subject<WorkflowLog>? _stepNotify;

    #endregion

    #region Constructors

    public WorkflowContext(IServiceScopeFactory scopeFactory, IWorkflowScheduler scheduler, ISchemaRuntime runtime): this(scopeFactory.CreateScope(), scheduler, runtime)
    {
    }
    
    private WorkflowContext(IServiceScope scope, IWorkflowScheduler scheduler, ISchemaRuntime runtime) : base(scope.ServiceProvider,  runtime)
    {
        _scope = scope;
        _scheduler = scheduler;
    }
    
    #endregion
    
    #region Properties

    /// <summary>
    /// The workflow unique identifier
    /// </summary>
    public Guid Id { get; private set; } = Guid.CreateVersion7();
    
    /// <summary>
    /// The creation time
    /// </summary>
    public DateTimeOffset CreateTime { get; private set; } = DateTimeOffset.UtcNow;

    /// <summary>
    /// The root workflow context id
    /// </summary>
    public Guid? RootId => _root?.Id;
    
    /// <summary>
    /// The workflow
    /// </summary>
    public WorkflowType? WorkflowType { get; private set; }
    
    /// <summary>
    /// The entry workflow node
    /// </summary>
    public BaseWorkflow? EntryWorkflow => _workflow;

    /// <summary>
    /// The token cancelled when the workflow context is terminated
    /// </summary>
    internal CancellationToken CancellationToken => _lifetime.Token;

    #endregion

    #region Backup & Restore

    /// <summary>
    /// Backup the workflow context state
    /// </summary>
    private WorkflowContextSnapshot? Backup(bool forks = false)
    {
        if (_workflow == null || WorkflowType == null) return null;
        return new WorkflowContextSnapshot
        {
            Workflow = WorkflowType.Name,
            Start = _workflow.Name,
            CreateTime = CreateTime,
            UpdateTime = DateTimeOffset.UtcNow,
            RootId = _root?.Id ?? Guid.Empty,
            Id = Id,
            Status = IsWorkflowTerminatable(_workflow) ? WorkflowStatus.Done : WorkflowStatus.Running,
            Nodes = _states.Select(kv => new WorkflowNodeSnapshot
            {
                Name = kv.Key,
                Status = kv.Value.Status,
                Error = kv.Value.Error,
                Payload = kv.Value.PayloadSave ? kv.Value.Payload?.ToJson() : null,
                Session = kv.Value.HasSession 
                    ? Extension.ToJsonNode((object?)((dynamic)kv.Value).Session, true)
                    : null
            }).ToArray(),
            Forks = forks
                ? _states.Values
                    .Where(s => s.ForkContexts != null)
                    .SelectMany(s => s.ForkContexts!.Values)
                    .Where(c => c._workflow != null)
                    .Select(c => c.Backup()!)
                    .ToArray()
                : null,
        };
    }

    /// <summary>
    /// Restore the workflow context state
    /// </summary>
    private void Restore(WorkflowContextSnapshot? snapshot)
    {
        if (snapshot is not { Status: WorkflowStatus.Running }) return;
        Id = snapshot.Id;
        CreateTime = snapshot.CreateTime;

        // restore states
        foreach (var nodeSnapshot in snapshot.Nodes)
        {
            BaseWorkflow? node = _workflow?.FindByName(nodeSnapshot.Name);
            if (node == null) continue;
            
            WorkflowState state = GetOrCreateWorkflowState(nodeSnapshot.Name);
            state.Status = nodeSnapshot.Status;
            state.Error = nodeSnapshot.Error;
            state.Payload = node.PayloadType?.Create(this, nodeSnapshot.Payload);
            if (state.HasSession && nodeSnapshot.Session != null)
            {
                try
                {
                    ((dynamic)state).Session = nodeSnapshot.Session.FromJson(state.GetType().GetGenericArguments()[0]);
                }
                catch
                {
                    // pass
                    ((dynamic)state).Session = null;
                }
            }
            // the session (e.g. subscription) can't survive a restart, re-process the node to re-subscribe
            // normally they use subscription need re-subscribe
            if (state.HasSession && state.Status == WorkflowStatus.Running) 
                state.Status = WorkflowStatus.Waiting;
        }
        
        // restore forked contexts
        if (snapshot.Forks != null)
        {
            foreach (var forkSnapshot in snapshot.Forks)
            {
                BaseWorkflow? startNode = _workflow?.FindByName(forkSnapshot.Start);
                if (startNode == null) continue;
                
                WorkflowState state = GetOrCreateWorkflowState(startNode.Name);
                
                WorkflowContext forkContext = new WorkflowContext(_scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(), _scheduler, Runtime);
                forkContext.Initialize(WorkflowType!, startNode, this, forkSnapshot);
                
                state.ForkContexts ??= new ConcurrentDictionary<Guid, WorkflowContext>();
                state.ForkContexts[forkContext.Id] = forkContext; // record the forked context
            }
        }
        
        // schedule the workflow context for processing
        _scheduler.Schedule(this);
    }

    #endregion

    #region Methods

    /// <summary>
    /// Init the workflow context with app workflow node schemas
    /// </summary>
    internal IDisposable? Initialize(WorkflowType workflowType, BaseWorkflow workflow, WorkflowContext? root = null, WorkflowContextSnapshot? snapshot = null, IValueAccess[]? args = null, IObserver<WorkflowLog>? logObserver = null)
    {
        // init the workflow context
        WorkflowType = workflowType;
        _workflow = workflow;
        _root = root;
        _args = args;
        _states.Clear();
        
        // copy schema context item from root
        if (root != null) CopySchemaContextItem(root);
        if (workflowType.FullMode) FullMode = true;

        // observer
        IDisposable? sub = null;
        if (logObserver != null)
            sub = Subscribe(logObserver);

        // restore from snapshot
        if (snapshot != null)
        {
            Restore(snapshot);
            return sub;
        }
        
        // schedule the workflow context for processing
        // if root exists, the root will schedule this context
        if (root == null) _scheduler.Schedule(this);
        
        // save
        Persistence();

        return sub;
    }

    /// <summary>
    /// Subscribe a workflow log observer
    /// </summary>
    public IDisposable Subscribe(IObserver<WorkflowLog> logObserver)
    {
        _stepNotify ??= new();
        return _stepNotify.Subscribe(logObserver);
    }

    /// <summary>
    /// Subscribe a workflow log observer
    /// </summary>
    public IDisposable Subscribe(Action<WorkflowLog> logObserver) => Subscribe(Observer.Create(logObserver));

    /// <summary>
    /// Log workflow process informations
    /// </summary>
    public void LogWorkflow(BaseWorkflow workflow, JsonNode? message = null, object? payload = null, WorkflowLog? inner = null)
        => _stepNotify?.OnNext(new WorkflowLog(Id, workflow, inner?.Status ?? GetWorkflowStatus(workflow), message ?? inner?.Message, payload ?? inner?.Payload ?? GetWorkflowPayload(workflow), inner));

    /// <summary>
    /// Log workflow process informations
    /// </summary>
    private void LogWorkflow(JsonNode? message = null, object? payload = null)
        => _stepNotify?.OnNext(new WorkflowLog(Id, null, GetWorkflowStatus(), message, payload ?? GetWorkflowPayload()));

    /// <summary>
    /// Gets the payload by name
    /// </summary>
    public IValueAccess? GetWorkflowPayload(string name)
    {
        string[] paths = name.Split(".", 2, StringSplitOptions.RemoveEmptyEntries);
        if (paths.Length == 0) return null;

        // steps
        var data = _args?.FirstOrDefault(a => paths[0].Equals(a.GetProperty<Name>()?.Value, StringComparison.OrdinalIgnoreCase))
            ?? (_states.TryGetValue(paths[0], out WorkflowState? state)
                ? state.Payload
                : _root?.GetWorkflowPayload(paths[0]));
        
        // check nested payload
        return paths.Length > 1 ? data?.GetAccessValue(paths[1]) : data;
    }

    /// <summary>
    /// Gets the payload by workflow
    /// </summary>
    public IValueAccess? GetWorkflowPayload(BaseWorkflow workflow) 
        => GetWorkflowPayload(workflow.Name);
    
    /// <summary>
    /// Gets the current workflow status
    /// </summary>
    /// <returns></returns>
    public WorkflowStatus GetWorkflowStatus()
    {
        if (_workflow == null) return WorkflowStatus.Terminated;

        // the next node to process decides the status while the workflow can still advance
        if (GetNextWorkflowToProcess(_workflow) is { } next) return next.Item2.Status;

        // a running node is suspended (waiting for an event, an interaction or a delay), the workflow is still alive
        return _states.Values.Any(state => state.Status == WorkflowStatus.Running)
            ? WorkflowStatus.Running
            : WorkflowStatus.Terminated;
    }
    
    /// <summary>
    /// Gets the workflow status by name
    /// </summary>
    public WorkflowStatus GetWorkflowStatus(string name) 
        => (_states.TryGetValue(name, out WorkflowState? state) ? state.Status : _root?.GetWorkflowStatus(name))
            ?? WorkflowStatus.Waiting;

    /// <summary>
    /// Gets the workflow status by workflow
    /// </summary>
    public WorkflowStatus GetWorkflowStatus(BaseWorkflow workflow) 
        => GetWorkflowStatus(workflow.Name);

    /// <summary>
    /// Gets the first error reported by a workflow node, or null when no node failed.
    /// The terminal workflow log does not carry the node error, so observers call this when a
    /// workflow ends without a payload.
    /// </summary>
    public string? GetWorkflowError()
    {
        foreach (KeyValuePair<string, WorkflowState> pair in _states)
        {
            if (pair.Value.Status == WorkflowStatus.Error && !string.IsNullOrWhiteSpace(pair.Value.Error))
                return $"{pair.Key}: {pair.Value.Error}";
        }

        foreach (WorkflowState state in _states.Values)
        {
            if (state.ForkContexts is null) continue;
            foreach (WorkflowContext fork in state.ForkContexts.Values)
            {
                if (fork.GetWorkflowError() is { } error) return error;
            }
        }

        return null;
    }

    /// <summary>
    /// Gets the forked workflow context by id
    /// </summary>
    public WorkflowContext? GetForkedWorkflowContextById(Guid id)
    {
        if (Id == id) return this;
        
        foreach ((string name, WorkflowState value) in _states)
        {
            BaseWorkflow? workflow = _workflow?.FindByName(name);
            if (workflow == null) continue;
            if (value.ForkContexts == null) continue;
            if (value.ForkContexts.TryGetValue(id, out WorkflowContext? ctx)) return ctx;

            // full check has forks in next nodes
            if (workflow.HasForksInNextNodes)
            {
                foreach (var (_, forkContext) in value.ForkContexts)
                {
                    ctx = forkContext.GetForkedWorkflowContextById(id);
                    if (ctx != null) return ctx;
                }
            }
        }
        return null;
    }

    /// <summary>
    /// Gets the forked workflow contexts by name
    /// </summary>
    public IEnumerable<WorkflowContext> GetForkedWorkflowContexts(string name)
    {
        if (!_states.TryGetValue(name, out WorkflowState? state) || state.ForkContexts == null) yield break;
        foreach ((_, WorkflowContext context) in state.ForkContexts)
            yield return context;
    }

    /// <summary>
    /// Gets the forked workflow contexts by workflow
    /// </summary>
    public IEnumerable<WorkflowContext> GetForkedWorkflowContexts(BaseWorkflow workflow)
    {
        foreach (WorkflowContext ctx in GetForkedWorkflowContexts(workflow.Name))
            yield return ctx;
    }
    
    /// <summary>
    /// The workflow node is done with payload
    /// <returns>The fork workflow context if created</returns>
    /// </summary>
    public WorkflowContext? Done(string name, IValueAccess? payload = null, bool init = false, Action<ISchemaContext>? callBack = null)
    {
        BaseWorkflow workflow = _workflow?.FindByName(name)
            ?? throw new InvalidOperationException($"Workflow node {name} not found in the context");

        LogDebug($"[WorkflowContext][{WorkflowType!.Name}]{Id} Done [Workflow] {name}");
        
        // get or create the workflow state
        WorkflowState state = GetOrCreateWorkflowState(name);
        
        // fork the workflow context for next nodes
        if (workflow.Fork && (workflow != _workflow || _root == null) && workflow.Next is { Length: > 0 })
        {
            // check the fork key, must all provided
            string forkKey = string.Empty;
            
            if (workflow.ForkKey is { Length: > 0 })
            {
                if (workflow.ForkKey.Length == 1 && workflow.ForkKey[0].Equals(NODE_SELF))
                {
                    if (payload == null || payload.IsEmpty)
                        return ForkFailed(workflow, $"The fork key '{NODE_SELF}' is required but the payload is empty");
                    forkKey = payload.ToString()!;
                }
                else
                {
                    string[] keys = new  string[workflow.ForkKey.Length];
                    for (int i = 0; i < workflow.ForkKey.Length; i++)
                    {
                        var forkKeyNode = (payload as StructNode)?.GetAccessValue(workflow.ForkKey[i]);
                        if (forkKeyNode == null || forkKeyNode.IsEmpty)
                            return ForkFailed(workflow, $"The fork key '{workflow.ForkKey[i]}' is missing in the payload");
                        keys[i] = forkKeyNode.ToString()!;
                    }
                    forkKey = string.Join('/', keys);
                }
            }

            // check the previous fork contexts
            if (!string.IsNullOrEmpty(forkKey) && state.ForkContexts is { IsEmpty: false })
            {
                // Check existed forks
                foreach (var (_, workflowContext) in state.ForkContexts)
                {
                    if (workflow.ForkKey!.Length == 1 && workflow.ForkKey[0].Equals(NODE_SELF))
                    {
                        var forkPayload = workflowContext.GetWorkflowPayload(workflow.Name);
                        if (forkPayload == null || forkPayload.IsEmpty || !forkPayload.ToString()!.Equals(forkKey)) continue; 
                    }
                    else
                    {
                        var forkPayload = workflowContext.GetWorkflowPayload(workflow.Name) as StructNode;
                        if (forkPayload == null) continue; // cover case but won't happen

                        string[] keys = new string[workflow.ForkKey!.Length];
                        for (int i = 0; i < workflow.ForkKey.Length; i++)
                        {
                            var forkKeyNode = forkPayload.GetAccessValue(workflow.ForkKey[i]);
                            if (forkKeyNode == null || forkKeyNode.IsEmpty) break;
                            keys[i] = forkKeyNode.ToString()!;
                        }

                        if (keys.Any(string.IsNullOrEmpty) || !string.Join('/', keys).Equals(forkKey)) continue;
                    }

                    // cancel
                    if (workflow.CancelPre)
                    {
                        workflowContext.TryCancel();
                    }
                    else
                    {
                        LogDebug("[WorkflowContext]{Guid} Fork skipped for existing fork key [BaseWorkflow] {Name} [ForkKey] {Key}", Id, name, forkKey);
                        return null; // skip fork
                    }
                }
            }
            
            // Fork a new workflow context for next nodes
            WorkflowContext context = new (_scope.ServiceProvider.GetRequiredService<IServiceScopeFactory>(), _scheduler, Runtime);
            context.Initialize(WorkflowType!, workflow, this, logObserver: Observer.Create<WorkflowLog>(log => LogWorkflow(workflow, inner: log))); // forward the forked logs to the current subscribers
            context.Done(workflow.Name, payload, true, callBack);

            state.ForkContexts ??= new  ConcurrentDictionary<Guid, WorkflowContext>();
            state.ForkContexts[context.Id] = context; // record the forked context
            _scheduler.Schedule(context); // schedule the new workflow context for next processing
            return context;
        }

        // record the done state
        state.Status = WorkflowStatus.Done;
        state.Payload = payload;

        // call back
        Callback(name, callBack);

        // Log
        LogWorkflow(workflow);

        // schedule the workflow context for next processing
        if (!init && workflow is not IWorkflowReturn) _scheduler.Schedule(this); 
        
        // save
        Persistence();

        return null;
    }
    
    /// <summary>
    /// The workflow node is done with payload
    /// </summary>
    public void Done(BaseWorkflow workflow, IValueAccess? payload = null, Action<ISchemaContext>? callBack = null) 
        => Done(workflow.Name, payload, false, callBack);

    /// <summary>
    /// The fork can't be created, fail the node explicitly instead of leaving it running forever
    /// </summary>
    WorkflowContext? ForkFailed(BaseWorkflow workflow, string message)
    {
        Error(workflow.Name, message);

        // schedule the workflow context for processing, so the failed branch is terminated
        _scheduler.Schedule(this);
        return null;
    }
    
    /// <summary>
    /// The workflow node has error
    /// </summary>
    public void Error(string name, string exception, Action<ISchemaContext>? callBack = null)
    {
        BaseWorkflow workflow = _workflow?.FindByName(name)
            ?? throw new InvalidOperationException($"Workflow node {name} not found in the context");

        WorkflowState state = GetOrCreateWorkflowState(name);
        state.Status = WorkflowStatus.Error;
        state.Error = exception;

        // call back
        Callback(name, callBack);

        // Log
        LogWorkflow(workflow);
        LogError($"[WorkflowContext]{Id} Error [BaseWorkflow] {name} [Exception] {exception}");

        // schedule the workflow context for processing, so the failed branch is terminated
        _scheduler.Schedule(this);

        // save
        Persistence();
    }
    
    /// <summary>
    /// The workflow node has error
    /// </summary>
    public void Error(string name, Exception exception, Action<ISchemaContext>? callBack = null) => Error(name, exception.GetInnermostException().Message, callBack);

    /// <summary>
    /// The workflow node has error
    /// </summary>
    public void Error(BaseWorkflow workflow, string exception, Action<ISchemaContext>? callBack = null) => Error(workflow.Name, exception, callBack);

    /// <summary>
    /// The workflow node has error
    /// </summary>
    public void Error(BaseWorkflow workflow, Exception exception, Action<ISchemaContext>? callBack = null) => Error(workflow.Name, exception.GetInnermostException().Message, callBack);

    /// <summary>
    /// Goto the workflow node by name
    /// </summary>
    public void Goto(string name, string? newName = null, Action<ISchemaContext>? callBack = null)
    {
        BaseWorkflow oldWorkflow = _workflow?.FindByName(name) ?? throw new InvalidOperationException($"BaseWorkflow node {name} not found in the context");
        BaseWorkflow? newWorkflow = newName != null 
            ? _workflow?.FindByName(newName) 
                ?? throw new InvalidOperationException($"BaseWorkflow node {newName} not found in the context")
                : null;
        
        var state = GetOrCreateWorkflowState(name);
        state.Status = WorkflowStatus.Done;

        if (newWorkflow != null)
        {
            // reset the workflow states from the target node
            void ResetWorkflowState(BaseWorkflow wf)
            {
                if (_states.TryGetValue(wf.Name, out WorkflowState? s))
                {
                    s.Status = WorkflowStatus.Waiting;
                    s.Error = null;
                }

                if (wf.Next == null) return;
                foreach (var next in wf.Next)
                    ResetWorkflowState(next);
            }

            ResetWorkflowState(newWorkflow);

            // done previous
            void DonePreviousState(BaseWorkflow wf)
            {
                if (wf.Previous is { Length: > 0})
                {
                    foreach(var p in wf.Previous)
                    {
                        if (_states.TryGetValue(p.Name, out WorkflowState? s))
                        {
                            if (s.Status == WorkflowStatus.Waiting) {
                                s.Status = WorkflowStatus.Done;
                                DonePreviousState(p);
                            }
                        }
                        else
                        {
                            var state = GetOrCreateWorkflowState(p);
                            state.Status = WorkflowStatus.Done;
                            DonePreviousState(p);
                        }
                    }
                }
            }
            DonePreviousState(newWorkflow);
        }

        // call back
        Callback(name, callBack);

        // Log
        LogWorkflow(oldWorkflow);

        // schedule the workflow context for processing
        _scheduler.Schedule(this);
        
        // save
        Persistence();
    }

    /// <summary>
    /// Goto the workflow node
    /// </summary>
    public void Goto(BaseWorkflow workflow, string? newName = null, Action<ISchemaContext>? callBack = null) 
        => Goto(workflow.Name, newName, callBack);

    /// <summary>
    /// Terminate the workflow branch by name
    /// </summary>
    /// <param name="name">The workflow name</param>
    /// <param name="inner">Recursive call</param>
    /// <exception cref="InvalidOperationException"></exception>
    public void Terminate(string name, bool inner = false, Action<ISchemaContext>? callBack = null)
    {
        BaseWorkflow workflow = _workflow?.FindByName(name)
                                ?? throw new InvalidOperationException($"BaseWorkflow node {name} not found in the context");
        var state = GetOrCreateWorkflowState(name);
        state.Status = WorkflowStatus.Terminated;

        // terminate the forked branches started by this node, they run in their own contexts
        if (state.ForkContexts is { Count: > 0 })
        {
            foreach ((_, WorkflowContext forkContext) in state.ForkContexts)
                forkContext.TerminateBackground();
        }

        if (workflow.Next != null)
        {
            foreach (var next in workflow.Next)
            {
                if (next.Previous is { Length: > 0 } && next.Previous.All(p => GetWorkflowStatus(p) == WorkflowStatus.Terminated))
                    Terminate(next.Name, true);
            }
        }

        // Recursion call return
        if (inner) return;

        // call back
        Callback(name, callBack);

        // Log
        LogWorkflow(workflow);
        LogDebug("[WorkflowContext]{Guid} Terminate Branch [BaseWorkflow] {Name}", Id, name);

        // schedule the workflow context for processing
        _scheduler.Schedule(this);
        
        // save
        Persistence();
    }
    
    /// <summary>
    /// Terminate the workflow branch
    /// </summary>
    /// <param name="workflow"></param>
    public void Terminate(BaseWorkflow workflow, Action<ISchemaContext>? callBack = null) 
        => Terminate(workflow.Name, false, callBack);
    
    /// <summary>
    /// Whether the workflow is un-cancelled
    /// </summary>
    bool IsUnCancellable(BaseWorkflow? workflow = null)
    {
        workflow ??= _workflow;
        if (workflow == null) return false;
        
        return GetOrCreateWorkflowState(workflow).Status switch
        {
            WorkflowStatus.Running => workflow.UnCancelable,
            WorkflowStatus.Waiting => false,
            _ => workflow.Next != null && workflow.Next.Any(IsUnCancellable)
        };
    }

    /// <summary>
    /// Gets the payload of the workflow
    /// </summary>
    public IValueAccess? GetWorkflowPayload()
    {
        if (_workflow is null) return null;

        // a done return node defines the workflow result and takes precedence over the terminal nodes
        if (TryGetDoneReturnPayload(out IValueAccess? returned)) return returned;

        if (WorkflowType?.Payload is null) return null;
        foreach (var v in GetFinalPayload(_workflow))
            if (v.Type.IsAssignableTo(WorkflowType.Payload))
                return v;
        return null;
    }

    /// <summary>
    /// Finds the payload of a done return node, the return node ends the workflow early
    /// </summary>
    bool TryGetDoneReturnPayload(out IValueAccess? payload)
    {
        payload = null;
        if (_workflow == null) return false;

        foreach ((string name, WorkflowState state) in _states)
        {
            if (state.Status != WorkflowStatus.Done) continue;
            if (_workflow.FindByName(name) is not IWorkflowReturn || state.Payload == null || state.Payload.IsEmpty) continue;
            payload = state.Payload;
            return true;
        }
        return false;
    }
    
    /// <summary>
    /// Try process the workflow
    /// </summary>
    public async Task ProcessAsync()
    {
        if (_workflow == null) return;
        
        await _processLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_workflow == null) return;

            // Find the next workflow nodes to process
            var next = GetNextWorkflowToProcess(_workflow);
            if (next == null)
            {
                // All done
                if (IsWorkflowTerminatable(_workflow))
                    await TerminateAsync().ConfigureAwait(false);
                return;
            }

            BaseWorkflow workflow = next.Value.Item1;
            WorkflowState state = next.Value.Item2;
            try
            {
                LogInformation($"[WorkflowContext]{Id} Processing [BaseWorkflow] {workflow.Name}");

                // Change status
                state.Status = WorkflowStatus.Running;
                LogWorkflow(workflow);

                // Process the workflow
                await state.ProcessAsync(this, workflow).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                // Mark error
                state.Status = WorkflowStatus.Error;
                state.Error = ex.GetInnermostException().Message;
                LogWorkflow(workflow, state.Error);
            }
        }
        finally
        {
            _processLock.Release();
        }

        _scheduler.Schedule(this);
    }
    
    void TryCancel()
    {
        if (!IsUnCancellable())
            TerminateBackground();
    }

    /// <summary>
    /// Terminate the workflow context in background, the process lock guarantees the current process is not disposed halfway
    /// </summary>
    internal void TerminateBackground()
    {
        Task.Run(async () =>
        {
            try
            {
                await _processLock.WaitAsync().ConfigureAwait(false);
                try
                {
                    await TerminateAsync().ConfigureAwait(false);
                }
                finally
                {
                    _processLock.Release();
                }
            }
            catch (ObjectDisposedException)
            {
                // the context is already released
            }
            catch (Exception ex)
            {
                LogError($"[WorkflowContext]{Id} Error [Terminate] {ex.GetInnermostException().Message}");
            }
        });
    }

    /// <summary>
    /// Terminate the workflow context
    /// </summary>
    public async Task TerminateAsync()
    {
        try
        {
            _lifetime.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // the context is already terminated
        }

        LogInformation($"[WorkflowContext]{Id} Terminated");
        
        foreach ((string name, WorkflowState value) in _states)
        {
            // release workflow state
            BaseWorkflow? workflow = _workflow?.FindByName(name);
            if (workflow != null) await value.ReleaseAsync(this, workflow).ConfigureAwait(false);
            if (value.Status is WorkflowStatus.Running or WorkflowStatus.Waiting)
                value.Status = WorkflowStatus.Terminated;
            
            if (value.ForkContexts is not { Count: > 0 }) continue;
            foreach ((_, WorkflowContext key) in value.ForkContexts)
                await key.TerminateAsync().ConfigureAwait(false);
        }
        
        await PersistenceAsync().ConfigureAwait(false);

        // the terminal log carries the node error so observers can report it, the payload may legitimately be empty
        LogWorkflow(GetWorkflowError() is { } error ? JsonValue.Create(error) : null);
        Dispose();
    }
        
    #endregion
    
    #region Persistence

    /// <summary>
    /// Persist the workflow context state
    /// </summary>
    void Persistence(bool immediate = false)
    {
        if (WorkflowType?.Persistence != true) return;

        Interlocked.Increment(ref _version);

        if (immediate)
        {
            PersistenceAsync().ConfigureAwait(false).GetAwaiter().GetResult();
            return;
        }
        
        int curr = _version;
        Task.Run(async () =>
        {
            await Task.Delay(2000).ConfigureAwait(false);
            if (curr != _version) return;
            await PersistenceAsync().ConfigureAwait(false);
        });
    }
    
    /// <summary>
    /// Save the workflow context state asynchronously
    /// </summary>
    async Task PersistenceAsync()
    {
        if (WorkflowType?.Persistence != true) return;

        Interlocked.Increment(ref _version);
        if (_version > 10e6) Interlocked.Exchange(ref _version, 1); // reset version to avoid overflow
        
        using IServiceScope scope = _scope.ServiceProvider.CreateScope();
        var persistence = scope.ServiceProvider.GetService<IWorkflowContextPersistence>();
        if (persistence != null)
        {
            WorkflowContextSnapshot? snapshot = Backup();
            if (snapshot != null) await persistence.SaveAsync(snapshot).ConfigureAwait(false);
        }
    }

    private int _version = 1;

    #endregion

    #region IDisposable

    /// <inheritdoc />
    protected override void Dispose(bool disposing)
    {
        if (!disposing || Interlocked.Exchange(ref _disposed, 1) == 1) return;

        base.Dispose(disposing);

        // remove from root fork contexts
        if (_root != null && _workflow is { } workflow 
                          && _root._states.TryGetValue(workflow.Name, out WorkflowState? state) 
                          && state.ForkContexts != null)
        {
            state.ForkContexts.TryRemove(Id, out _);
        }

        _stepNotify?.Dispose();
        _stepNotify = null;
        _workflow = null;
        _lifetime.Cancel();
        _lifetime.Dispose();
        _scope.Dispose();
    }

    private int _disposed;

    #endregion

    #region Inner Type

    /// <summary>
    /// The workflow state
    /// </summary>
    private class WorkflowState
    {
        /// <summary>
        /// The workflow status
        /// </summary>
        public WorkflowStatus Status { get; set; } = WorkflowStatus.Waiting;
        
        /// <summary>
        /// save payload flag
        /// </summary>
        public bool PayloadSave { get; set; }

        /// <summary>
        /// The workflow payload
        /// </summary>
        public IValueAccess? Payload { get; set; }
        
        /// <summary>
        /// The workflow error
        /// </summary>
        public string? Error { get; set; }
        
        /// <summary>
        /// The forked workflow contexts
        /// </summary>
        public ConcurrentDictionary<Guid, WorkflowContext>? ForkContexts { get; set; }
        
        /// <summary>
        /// Has session
        /// </summary>
        public virtual bool HasSession => false;

        /// <summary>
        /// Process the workflow without session
        /// </summary>
        public virtual async Task ProcessAsync(WorkflowContext context, BaseWorkflow workflow)
        {
            MethodInfo processMethod = workflow.GetType().GetMethod(BaseWorkflow.WORKFLOW_PROCESS_METHOD)!;
            ParameterInfo[] parameters = processMethod.GetParameters();
            object?[] args = [context];
            if (workflow.Args is { Length: > 0 })
            {
                args = new object?[Math.Max(workflow.Args.Length + 1, parameters.Length)];
                args[0] = context;
                for (int i = 0; i < workflow.Args.Length; i++)
                {
                    var arg = workflow.Args[i];
                    if (string.IsNullOrEmpty(arg.Source))
                    {
                        args[i + 1] = (arg.ValueType?.GetCsharpType() ?? parameters[i + 1].ParameterType).TryConvert(arg.Value, out object? res)  ? res : null;
                    }
                    else
                    {
                        var payload = context.GetWorkflowPayload(arg.Source);
                        args[i + 1] = payload?.GetValue(arg.ValueType?.GetCsharpType() ?? parameters[i + 1].ParameterType);
                    }
                }
            }
            Task? task = (Task?)processMethod.Invoke(workflow, args);
            if (task != null) await task.ConfigureAwait(false);
        }
        
        /// <summary>
        /// Release the workflow state
        /// </summary>
        public virtual Task ReleaseAsync(WorkflowContext context, BaseWorkflow workflow)
        {
            return Task.CompletedTask;
        }
    }

    /// <summary>
    ///  The workflow state with session
    /// </summary>
    private class WorkflowState<T>: WorkflowState
    {
        public override bool HasSession => true;

        /// <summary>
        /// Process the workflow with session
        /// </summary>
        public override async Task ProcessAsync(WorkflowContext context, BaseWorkflow workflow)
        {
            MethodInfo processMethod = workflow.GetType().GetMethod(BaseWorkflow.WORKFLOW_PROCESS_METHOD)!;
            ParameterInfo[] parameters = processMethod.GetParameters();
            object?[] args = [context, Session];
            if (workflow.Args is { Length: > 0 })
            {
                args = new object?[workflow.Args.Length + 2];
                args[0] = context;
                args[1] = Session;
                for (int i = 0; i < workflow.Args.Length; i++)
                {
                    var arg = workflow.Args[i];
                    if (string.IsNullOrEmpty(arg.Source))
                    {
                        args[i + 2] = (arg.ValueType?.GetCsharpType() ?? parameters[i + 2].ParameterType).TryConvert(arg.Value, out object? res)  ? res : null;
                    }
                    else
                    {
                        var payload = context.GetWorkflowPayload(arg.Source);
                        args[i + 2] = payload?.GetValue(arg.ValueType?.GetCsharpType() ?? parameters[i + 2].ParameterType);
                    }
                }
            }
            Task<T>? task = (Task<T>?)processMethod.Invoke(workflow, args);
            if (task != null) Session = await task.ConfigureAwait(false);
        }

        /// <summary>
        /// Release the workflow state
        /// </summary>
        public override async Task ReleaseAsync(WorkflowContext context, BaseWorkflow workflow)
        {
            await ((IWorkflowSession<T>)workflow).ReleaseSessionAsync(context, Session).ConfigureAwait(false);
            Session = default;
        }

        /// <summary>
        /// The session
        /// </summary>
        public T? Session { get; internal set; }
    }

    #endregion

    #region Utility

    void Callback(string name, Action<ISchemaContext>? callBack = null)
    {
        if (callBack != null)
        {
            try
            {
                callBack.Invoke(this);
            }
            catch (Exception ex)
            {
                LogError($"[WorkflowContext]{Id} Error [BaseWorkflow] {name} [Exception] {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Gets the next workflow to process
    /// </summary>
    /// <returns></returns>
    (BaseWorkflow, WorkflowState)? GetNextWorkflowToProcess(BaseWorkflow workflow)
    {
        WorkflowState state = GetOrCreateWorkflowState(workflow.Name);
        if (state.Status == WorkflowStatus.Waiting)
        {
            // check previous
            var prevs = workflow.Previous != null ? workflow.Previous.Select(prev => GetOrCreateWorkflowState(prev)).ToArray() : null;
            if (prevs is { Length: > 0 } && !(prevs.Any(p => p.Status == WorkflowStatus.Done) && prevs.All(p => p.Status == WorkflowStatus.Done || p.Status == WorkflowStatus.Terminated)))
                return null; // previous not done yet
            
            return (workflow, state);
        }

        if (state.Status == WorkflowStatus.Done && workflow.Next != null)
        {
            foreach (var next in workflow.Next)
            {
                var result = GetNextWorkflowToProcess(next);
                if (result != null) return result;
            }
        }
        
        // means all processed
        return null;
    }
    
    /// <summary>
    /// Check if the workflow is terminatable
    /// </summary>
    bool IsWorkflowTerminatable(BaseWorkflow workflow)
    {
        if (_states.TryGetValue(workflow.Name, out WorkflowState? state))
        {
            switch (state.Status)
            {
                case WorkflowStatus.Error or WorkflowStatus.Terminated:
                    return true;
                case WorkflowStatus.Waiting or WorkflowStatus.Running:
                    return false;
            }
        }
        else
        {
            return false;
        }

        return workflow.Next == null || workflow.Next.All(IsWorkflowTerminatable);
    }

    /// <summary>
    /// Gets the final payloads
    /// </summary>
    IEnumerable<IValueAccess> GetFinalPayload(BaseWorkflow workflow)
    {
        if (!workflow.Fork && _states.TryGetValue(workflow.Name, out WorkflowState? state) && state.Status == WorkflowStatus.Done)
        {
            if (workflow.Next == null || workflow.Next.Length == 0)
            {
                if (state.Payload != null)
                    yield return state.Payload;
            }
            else
            {
                foreach (var next in workflow.Next)
                    foreach (var v in GetFinalPayload(next))
                        yield return v;
            }
        }
    }
    
    /// <summary>
    /// Gets or create the workflow state
    /// </summary>
    WorkflowState GetOrCreateWorkflowState(string name)
    {
        BaseWorkflow workflow = _workflow?.FindByName(name)
            ?? throw new InvalidOperationException($"BaseWorkflow node {name} not found in the context");
        var state = _states.GetOrAdd(workflow.Name, (_) =>
        {
            Type workflowType = workflow.GetType();
            Type? inter = workflowType.GetInterfaces().FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IWorkflowSession<>));
            if (inter != null)
            {
                Type sessionType = inter.GetGenericArguments()[0];
                Type stateType = typeof(WorkflowState<>).MakeGenericType(sessionType);
                return (WorkflowState)Activator.CreateInstance(stateType)!;
            }
            return new WorkflowState();
        });
        state.PayloadSave = workflow.SavePayload;
        return state;
    }
    
    WorkflowState GetOrCreateWorkflowState(BaseWorkflow workflow) => GetOrCreateWorkflowState(workflow.Name);

    /// <summary>
    /// Re-schedule the workflow context for processing, used by nodes completed asynchronously
    /// </summary>
    internal void Reschedule() => _scheduler.Schedule(this);

    /// <summary>
    /// Whether the workflow node is still running in this context
    /// </summary>
    internal bool IsWorkflowRunning(BaseWorkflow workflow)
        => _workflow != null
           && _states.TryGetValue(workflow.Name, out WorkflowState? state)
           && state.Status == WorkflowStatus.Running;

    private readonly SemaphoreSlim _processLock = new(1,1);
    
    #endregion
}