namespace GhaylStack.Framework.Eventing.RabbitMq;

public sealed class RabbitMqOptions
{
    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string UserName { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string VirtualHost { get; set; } = "/";
    public string ExchangeName { get; set; } = string.Empty;
    public string QueuePrefix { get; set; } = string.Empty;
    public bool UseSsl { get; set; }
    public int PublishRetryCount { get; set; } = 3;
    public int PublishRetryDelayMs { get; set; } = 1000;

    internal const string ConfigurationError =
        "Configure RabbitMQ host, port, virtual host, credentials, existing exchange and queue prefix explicitly. Retry settings must be nonnegative.";

    internal bool IsConfigured() =>
        Port is > 0 and <= 65535 && PublishRetryCount >= 0 && PublishRetryDelayMs >= 0
        && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(VirtualHost)
        && !string.IsNullOrWhiteSpace(UserName) && !string.IsNullOrWhiteSpace(Password)
        && !string.IsNullOrWhiteSpace(ExchangeName) && !string.IsNullOrWhiteSpace(QueuePrefix);
}
