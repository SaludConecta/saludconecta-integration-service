using SaludConecta.Integration.Infrastructure.Configuration;
using SaludConecta.Integration.Infrastructure.Messaging;

namespace SaludConecta.Integration.UnitTests.Infrastructure;

public sealed class RabbitMqConnectionProviderTests
{
    [Fact]
    public void Should_UseDefaultVirtualHostWithoutTls_When_OnlyLocalSettingsAreGiven()
    {
        var factory = RabbitMqConnectionProvider.CreateConnectionFactory(new RabbitMqOptions
        {
            Host = "localhost",
            Port = 5672,
            Username = "saludconecta",
            Password = "saludconecta_local"
        });

        Assert.Equal("/", factory.VirtualHost);
        Assert.False(factory.Ssl.Enabled);
        Assert.Equal(5672, factory.Port);
    }

    [Fact]
    public void Should_UseVirtualHostAndTlsForBrokerHost_When_HostedBrokerSettingsAreGiven()
    {
        var factory = RabbitMqConnectionProvider.CreateConnectionFactory(new RabbitMqOptions
        {
            Host = "broker.example.test",
            Port = 5671,
            Username = "demo-user",
            Password = "demo-password",
            VirtualHost = "demo-user",
            UseTls = true
        });

        Assert.Equal("broker.example.test", factory.HostName);
        Assert.Equal(5671, factory.Port);
        Assert.Equal("demo-user", factory.VirtualHost);
        Assert.True(factory.Ssl.Enabled);
        Assert.Equal("broker.example.test", factory.Ssl.ServerName);
    }
}
