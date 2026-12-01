using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using SaludConecta.Integration.Infrastructure.Configuration;

namespace SaludConecta.Integration.Infrastructure.Messaging;

/// <summary>Single shared RabbitMQ connection, created lazily and recreated if it is closed.</summary>
public sealed class RabbitMqConnectionProvider(IOptions<RabbitMqOptions> options) : IAsyncDisposable
{
    private readonly SemaphoreSlim _lock = new(1, 1);
    private IConnection? _connection;

    public RabbitMqOptions Options => options.Value;

    public async Task<IConnection> GetConnectionAsync(CancellationToken cancellationToken)
    {
        if (_connection is { IsOpen: true })
        {
            return _connection;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            if (_connection is { IsOpen: true })
            {
                return _connection;
            }

            if (_connection is not null)
            {
                await _connection.DisposeAsync();
            }

            var factory = new ConnectionFactory
            {
                HostName = Options.Host,
                Port = Options.Port,
                UserName = Options.Username,
                Password = Options.Password,
                ClientProvidedName = Options.ServiceName,
                AutomaticRecoveryEnabled = true
            };
            _connection = await factory.CreateConnectionAsync(cancellationToken);
            return _connection;
        }
        finally
        {
            _lock.Release();
        }
    }

    public async Task DeclareExchangeAsync(IChannel channel, CancellationToken cancellationToken) =>
        await channel.ExchangeDeclareAsync(Options.Exchange, ExchangeType.Topic, durable: true, autoDelete: false, cancellationToken: cancellationToken);

    public async ValueTask DisposeAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}
