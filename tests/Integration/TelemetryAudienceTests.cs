using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.SignalR;
using Xunit;

namespace Cockpit.Integration;

public class TelemetryAudienceTests
{
    private sealed class Connection(string name) : HubCallerContext
    {
        public override string ConnectionId { get; } = Guid.NewGuid().ToString();
        public override string UserIdentifier => name;
        public override ClaimsPrincipal User { get; } = new(new ClaimsIdentity([new Claim(ClaimTypes.Name, name)], "fixture"));
        public override IDictionary<object, object?> Items { get; } = new Dictionary<object, object?>();
        public override IFeatureCollection Features { get; } = new FeatureCollection();
        public override CancellationToken ConnectionAborted => default;
        public bool Aborted { get; private set; }
        public override void Abort() => Aborted = true;
    }

    [Fact]
    public void LimitsApplyPerAccountAndAcrossTheHub()
    {
        var audience = new TelemetryAudience(true);
        var first = new Connection("first");
        Assert.True(audience.TryJoin(first));
        for (var i = 1; i < 8; i++) Assert.True(audience.TryJoin(new Connection("first")));
        Assert.False(audience.TryJoin(new Connection("first")));
        for (var i = 8; i < 64; i++) Assert.True(audience.TryJoin(new Connection($"user{i}")));
        Assert.False(audience.TryJoin(new Connection("other")));
        audience.Leave(first.ConnectionId);
        Assert.True(audience.TryJoin(new Connection("other")));
    }

    [Fact]
    public async Task SlowReceiverDoesNotBlockHealthyReceiverOrBypassRevocation()
    {
        var audience = new TelemetryAudience(true);
        var slow = new Connection("slow");
        var fast = new Connection("fast");
        var revoked = new Connection("revoked");
        foreach (var client in new[] { slow, fast, revoked }) Assert.True(audience.TryJoin(client));
        var delivered = false;
        var delivery = audience.DeliverAsync(c => c != revoked, (id, token) => {
            if (id == slow.ConnectionId) return Task.Delay(Timeout.Infinite, token);
            Assert.Equal(fast.ConnectionId, id);
            delivered = true;
            return Task.CompletedTask;
        }, default);
        Assert.True(delivered);
        await delivery.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(slow.Aborted);
        Assert.True(revoked.Aborted);
        Assert.False(fast.Aborted);
    }
}
