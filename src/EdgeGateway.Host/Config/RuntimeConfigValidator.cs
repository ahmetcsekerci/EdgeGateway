using System.Globalization;

namespace EdgeGateway.Host.Config;

/// <summary>
/// Canonical validation boundary for runtime configuration, shared by direct API
/// updates and signed configuration activation.
/// </summary>
public static class RuntimeConfigValidator
{
    public static string? GetValidationError(RuntimeConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);

        if (!double.IsFinite(config.Deadband) || config.Deadband < 0)
            return "Runtime deadband must be a finite non-negative value.";
        if (string.IsNullOrWhiteSpace(config.MqttHost))
            return "Runtime MQTT host is required.";
        if (config.MqttPort is < 1 or > 65535)
            return "Runtime MQTT port must be between 1 and 65535.";
        if (string.IsNullOrWhiteSpace(config.MqttTopic))
            return "Runtime MQTT topic is required.";
        if (!string.IsNullOrWhiteSpace(config.MqttCaCertificatePath) && !config.MqttUseTls)
            return "MQTT CA certificate requires TLS to be enabled.";
        if (!string.IsNullOrWhiteSpace(config.MqttClientCertificatePath) && !config.MqttUseTls)
            return "MQTT client certificate requires TLS to be enabled.";
        if (!string.IsNullOrWhiteSpace(config.MqttClientCertificatePassword)
            && string.IsNullOrWhiteSpace(config.MqttClientCertificatePath))
            return "MQTT client certificate password requires a client certificate.";
        if (!string.IsNullOrWhiteSpace(config.MqttTlsTargetHost) && !config.MqttUseTls)
            return "MQTT TLS target host requires TLS to be enabled.";
        if (!TimeSpan.TryParse(
                config.PurgeCheckInterval,
                CultureInfo.InvariantCulture,
                out var purgeInterval)
            || purgeInterval <= TimeSpan.Zero)
            return "Runtime purge interval must be a positive TimeSpan.";
        if (string.IsNullOrWhiteSpace(config.PurgeDiskPath))
            return "Runtime purge disk path is required.";
        if (config.PurgeMaxAgeDays < 1)
            return "Runtime purge max age must be at least one day.";
        if (string.IsNullOrWhiteSpace(config.ModbusHost))
            return "Runtime Modbus host is required.";
        if (config.ModbusPort is < 1 or > 65535)
            return "Runtime Modbus port must be between 1 and 65535.";
        if (config.ModbusUnitId is < 0 or > 255)
            return "Runtime Modbus unit ID must be between 0 and 255.";
        if (config.ModbusPollIntervalMs is < 50 or > 3_600_000)
            return "Runtime Modbus polling interval must be between 50 and 3600000 ms.";
        if (string.IsNullOrWhiteSpace(config.OpcUaEndpoint)
            || !Uri.TryCreate(config.OpcUaEndpoint, UriKind.Absolute, out _))
            return "Runtime OPC UA endpoint must be an absolute URI.";
        if (string.IsNullOrWhiteSpace(config.OpcUaSecurityPolicy))
            return "Runtime OPC UA security policy is required.";
        if (config.OpcUaAuthMode is not ("Anonymous" or "User" or "Certificate"))
            return "Runtime OPC UA auth mode is invalid.";
        if (config.ApprovalStructure is not ("RoleBased" or "ManagerBased"))
            return "Runtime approval structure is invalid.";
        if (config.EnableWorkOrderApproval
            && config.ApprovalStructure == "RoleBased"
            && string.IsNullOrWhiteSpace(config.ApprovalRoles))
            return "At least one approval role is required when role-based approval is enabled.";

        return null;
    }

    public static void Validate(RuntimeConfig config)
    {
        var error = GetValidationError(config);
        if (error is not null) throw new InvalidDataException(error);
    }
}
