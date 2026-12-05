﻿﻿﻿﻿using System.Collections.Concurrent;
using System.Reactive.Concurrency;
using System.Reactive.Linq;
using System.Reactive.Subjects;

namespace SchemaNode.Event;

/// <summary>
/// The default event dispatcher
/// </summary>
public class DefaultEventDispatcher : IEventDispatcher<BaseEvent>
{
    /// <summary>
    /// Dispatch the event
    /// </summary>
    public void DispatchEvent<TE>(TE @event) where TE : BaseEvent
    {
        string? root = !string.IsNullOrEmpty(@event.Topic) ? @event.Topic.Split(['/', '.'])[0] : null;
        Type eventType = @event.GetType().IsGenericType ? @event.GetType().GetGenericTypeDefinition() : @event.GetType();

        // topic subjects
        if (!string.IsNullOrEmpty(root)
            && _topicEventSubjects.TryGetValue(eventType, out var topicSubjects)
            && topicSubjects.TryGetValue(root, out var subject))
        {
            Task.Run(async () =>
            {
                await Task.Yield();
                subject.OnNext(@event);
            });
        }

        // global subjects (use the normalized type so open generic subscriptions still match)
        if (_globalEventSubjects.TryGetValue(eventType, out var globalSubject))
        {
            Task.Run(async () =>
            {
                await Task.Yield();
                globalSubject.OnNext(@event);
            });
        }
    }

    /// <summary>
    /// Subscribe to the application event
    /// </summary>
    public IDisposable SubscribeEvent<TE>(Type eventType, Action<TE> onEvent) where TE : BaseEvent
    {
        // GetGenericTypeDefinition throws for non-generic types, and most events (e.g. SchemaCreateEvent) are plain classes
        eventType = eventType.IsGenericType ? eventType.GetGenericTypeDefinition() : eventType;
        var subject = _globalEventSubjects.GetOrAdd(eventType, _ => new Subject<BaseEvent>());
        return subject.SubscribeOn(Scheduler.Default).Subscribe(e => onEvent((TE)e));
    }

    /// <summary>
    /// Subscribe topic event
    /// </summary>
    public IDisposable SubscribeTopicEvent<TE>(Type eventType, string topic, Action<TE> onEvent) where TE : BaseEvent
    {
        string? root = !string.IsNullOrEmpty(topic) ? topic.Split(['/', '.'])[0] : null;

        // global subscribe
        if (string.IsNullOrEmpty(root) || root == "*" || root == "#")
            return SubscribeEvent(eventType, onEvent);

        // GetGenericTypeDefinition throws for non-generic types, and most events (e.g. SchemaCreateEvent) are plain classes
        eventType = eventType.IsGenericType ? eventType.GetGenericTypeDefinition() : eventType;
        var topicSubjects = _topicEventSubjects.GetOrAdd(eventType, _ => new ConcurrentDictionary<string, Subject<BaseEvent>>());
        var subject = topicSubjects.GetOrAdd(root, _ => new Subject<BaseEvent>());
        return subject.SubscribeOn(Scheduler.Default).Subscribe(e => onEvent((TE)e));
    }

    private readonly ConcurrentDictionary<Type, Subject<BaseEvent>> _globalEventSubjects = new();
    private readonly ConcurrentDictionary<Type, ConcurrentDictionary<string, Subject<BaseEvent>>> _topicEventSubjects = [];
}
