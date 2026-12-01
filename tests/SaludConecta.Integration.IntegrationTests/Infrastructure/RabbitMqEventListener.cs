using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

namespace SaludConecta.Integration.IntegrationTests.Infrastructure;

/// <summary>Captures every event published to <c>saludconecta.events</c> and publishes test events.</summary>
public sealed class RabbitMqEventListener : IAsyncDisposable
{
    public const string Exchange = "saludconecta.events";

    private readonly ConcurrentQueue<CapturedEvent> _events = new();
    private IConnection? _connection;
    private IChannel? _channel;

    public async Task StartAsync(string connectionString)
    {
        var factory = new ConnectionFactory { Uri = new Uri(connectionString) };
        _connection = await factory.CreateConnectionAsync();
        _channel = await _connection.CreateChannelAsync();
        await _channel.ExchangeDeclareAsync(Exchange, ExchangeType.Topic, durable: true, autoDelete: false);
        var queue = await _channel.QueueDeclareAsync(string.Empty, durable: false, exclusive: true, autoDelete: true);
        await _channel.QueueBindAsync(queue.QueueName, Exchange, "#");
        var consumer = new AsyncEventingBasicConsumer(_channel);
        consumer.ReceivedAsync += (_, delivery) =>
        {
            var json = JsonDocument.Parse(Encoding.UTF8.GetString(delivery.Body.Span)).RootElement.Clone();
            _events.Enqueue(new CapturedEvent(delivery.RoutingKey, json));
            return Task.CompletedTask;
        };
        await _channel.BasicConsumeAsync(queue.QueueName, autoAck: true, consumer);
    }

    public IReadOnlyList<CapturedEvent> Events => _events.ToList();

    public void Clear() => _events.Clear();

    public async Task<CapturedEvent> WaitForAsync(string eventType, Func<JsonElement, bool>? predicate = null, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(30));
        while (DateTime.UtcNow < deadline)
        {
            var match = _events.FirstOrDefault(captured => captured.EventType == eventType && (predicate?.Invoke(captured.Payload) ?? true));
            if (match is not null)
            {
                return match;
            }

            await Task.Delay(200);
        }

        throw new TimeoutException($"{eventType} was not published. Captured: {string.Join(", ", _events.Select(captured => captured.EventType))}");
    }

    public async Task PublishAsync(string routingKey, object envelope)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(envelope, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        await _channel!.BasicPublishAsync(Exchange, routingKey, mandatory: false, new BasicProperties { ContentType = "application/json" }, body);
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null)
        {
            await _channel.DisposeAsync();
        }

        if (_connection is not null)
        {
            await _connection.DisposeAsync();
        }
    }
}

public sealed record CapturedEvent(string RoutingKey, JsonElement Envelope)
{
    public string EventType => Envelope.GetProperty("eventType").GetString()!;
    public JsonElement Payload => Envelope.GetProperty("payload");
}
