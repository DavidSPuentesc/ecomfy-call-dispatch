using Dispatch.Application;
using Dispatch.Domain;

namespace Dispatch.Tests.Support;

public sealed class RecordingEventPublisher : IEventPublisher
{
    public List<DomainEvent> Events { get; } = [];
    public void Publish(DomainEvent domainEvent) => Events.Add(domainEvent);
}
