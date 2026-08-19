using EdgeGateway.Core.Security;
using EdgeGateway.Infrastructure.Sqlite;

namespace EdgeGateway.Host.Testing;

/// <summary>Deterministic, Testing-environment-only data used by the browser stability gate.</summary>
internal sealed class StabilityTestData(ISqliteConnectionFactory connections)
{
    internal const string Password = "Stability-Only-Password!42";

    public async Task ResetAsync(CancellationToken cancellationToken = default)
    {
        await using var connection = connections.CreateConnection();
        await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
        var now = DateTimeOffset.UtcNow.ToString("O");

        // Roadmap capabilities added after the original STAB fixture own additional
        // lifecycle tables. Some of those schemas are hosted-service-created while
        // others are lazy-created by their repository. Conditional deletion keeps the
        // reset deterministic without duplicating production schema or failing when a
        // browser run has not opened that workspace yet. Child tables are cleared first
        // so foreign-key enforcement remains meaningful during tests.
        foreach (var table in new[]
        {
            "commissioning_events", "commissioning_checklist", "commissioning_projects",
            "migration_cutover_events", "migration_cutover_checklist", "migration_cutovers",
            "migration_reference_latest", "migration_tag_mappings", "migration_projects",
            "configuration_retirements", "recovery_drill_evidence",
            "incident_audit", "incident_alarm_links", "incident_work_order_links", "incidents",
        })
        {
            await DeleteTableIfExistsAsync(connection, transaction, table, cancellationToken);
        }

        await ExecuteAsync(connection, transaction, """
            DELETE FROM SensorData; DELETE FROM alarm_events; DELETE FROM alarm_rules;
            DELETE FROM work_order_history; DELETE FROM work_orders; DELETE FROM scada_screen_revisions;
            DELETE FROM scada_screens; DELETE FROM scada_layouts; DELETE FROM IndustrialDevices;
            DELETE FROM Assets; DELETE FROM Sites; DELETE FROM Tags; DELETE FROM users; DELETE FROM adapter_instances;
            """, cancellationToken);

        foreach (var (name, role) in new[] { ("viewer", "viewer"), ("operator", "operator"), ("supervisor", "supervisor"), ("admin", "admin") })
        {
            await ExecuteAsync(connection, transaction, """
                INSERT INTO users(username,password_hash,full_name,role,enabled,email,created_at)
                VALUES($name,$hash,$full,$role,1,$email,$now);
                """, cancellationToken, ("$name", name), ("$hash", PasswordHasher.Hash(Password)),
                ("$full", $"Stability {char.ToUpperInvariant(name[0])}{name[1..]}"), ("$role", role),
                ("$email", $"{name}@stability.invalid"), ("$now", now));
        }

        await ExecuteAsync(connection, transaction, """
            INSERT INTO Sites(Id,Name,Description,TimeZone,Location,Metadata,CreatedAt,UpdatedAt)
              VALUES('stability-site','Stability Plant','E2E fixture','UTC','Test Lab','{}',$now,$now);
            INSERT INTO Assets(Id,SiteId,Name,Description,AssetType,Criticality,Manufacturer,Model,SerialNumber,PhysicalLocation,Metadata,CreatedAt,UpdatedAt)
              VALUES('stability-line','stability-site','Packaging Line','E2E fixture','ProductionLine','High','EdgeGateway','Virtual','STAB-1','Test Lab','{}',$now,$now);
            INSERT INTO IndustrialDevices(Id,AssetId,Name,Description,Protocol,Manufacturer,Model,FirmwareVersion,EndpointIdentity,Metadata,CreatedAt,UpdatedAt)
              VALUES('stability-device','stability-line','Virtual PLC','Disconnected deterministic device','ModbusTcp','EdgeGateway','Virtual','1.0','stability.invalid:502','{}',$now,$now);
            INSERT INTO Tags(TagId,Name,Description,Unit,Enabled,Address,DataType,Protocol,AdapterInstance,ScanRateMs,Deadband,CreatedAt,UpdatedAt,AssetId,DeviceId,CanonicalPath,SemanticRole,ScanClassId,HistorianPolicyId)
              VALUES('stability-temperature','Line Temperature','E2E linked tag','°C',1,'40001','float','ModbusTcp','stability-adapter',1000,0.1,$now,$now,'stability-line','stability-device','Plant/Packaging/Temperature','Temperature','normal','always');
            INSERT INTO adapter_instances(id,name,protocol,host,port,enabled,created_at)
              VALUES('stability-adapter','Offline E2E fixture','ModbusTcp','127.0.0.1',9,0,$now);
            INSERT INTO SensorData(TagId,Timestamp,Value,Quality,CreatedAt) VALUES('stability-temperature',$past,42.5,0,$now),('stability-temperature',$now,43.0,0,$now);
            INSERT INTO alarm_rules(id,tag_id,name,severity,alarm_type,threshold_value,deadband,is_enabled,notify_email,created_at,updated_at)
              VALUES('stability-alarm','stability-temperature','High line temperature','Warning','High',45,0.5,1,0,$now,$now);
            INSERT INTO alarm_events(rule_id,tag_id,rule_name,severity,alarm_type,state,value_at_trigger,threshold_value,triggered_at,last_occurrence_time,occurrence_count,message_snapshot)
              VALUES('stability-alarm','stability-temperature','High line temperature','Warning','High','ActiveUnack',46,45,$now,$now,1,'E2E alarm');
            INSERT INTO work_orders(id,title,description,priority,status,triggered_by_alarm_id,due_date,created_at,updated_at)
              VALUES('stability-order','Inspect temperature sensor','E2E linked work order','High','Open','1',$future,$now,$now);
            INSERT INTO scada_layouts(id,name,type,is_default,layout_json,updated_at)
              VALUES('stability-layout','Stability Process','scada_process',1,'[]',$now);
            INSERT INTO scada_screens(id,name,description,type,canvas_width,canvas_height,lifecycle,draft_revision,published_revision,created_at,updated_at,published_at,published_by,metadata_json)
              VALUES('stability-screen','Stability Process','E2E published screen','scada_process',1366,768,'Published',1,1,$now,$now,$now,'stability-admin','{}');
            INSERT INTO scada_screen_revisions(screen_id,revision,lifecycle,document_json,fingerprint,changed_by,change_summary,changed_at)
              VALUES('stability-screen',1,'Published','{"widgets":[{"id":"tank-1","type":"tank","x":40,"y":40,"width":180,"height":260,"config":{"label":"Feed tank"}},{"id":"trend-1","type":"trend","x":260,"y":40,"width":620,"height":300,"config":{"tagIds":["stability-temperature"]}},{"id":"value-1","type":"value","x":920,"y":40,"width":220,"height":120,"config":{"tagId":"stability-temperature","label":"Temperature"}},{"id":"alarm-1","type":"alarmList","x":260,"y":380,"width":880,"height":260,"config":{}}]}','stability-fixture','stability-admin','STAB-1 fixture',$now);
            """, cancellationToken, ("$now", now), ("$past", DateTimeOffset.UtcNow.AddMinutes(-5).ToString("O")),
            ("$future", DateTimeOffset.UtcNow.AddDays(1).ToString("O")));

        // Roadmap-required representative large table. The canonical tag page
        // paginates this set, so the fixture detects accidental 1,000-row DOM
        // rendering without adding production-only virtualization.
        await ExecuteAsync(connection, transaction, """
            WITH RECURSIVE n(value) AS (SELECT 1 UNION ALL SELECT value + 1 FROM n WHERE value < 999)
            INSERT INTO Tags(TagId,Name,Description,Unit,Enabled,Address,DataType,Protocol,AdapterInstance,ScanRateMs,Deadband,CreatedAt,UpdatedAt,AssetId,DeviceId,CanonicalPath,SemanticRole,ScanClassId,HistorianPolicyId)
            SELECT printf('stability-zzbulk-%04d',value), printf('Fixture Tag %04d',value),'STAB-4 1000-row fixture','',1,
                   printf('%d',41000+value),'float','ModbusTcp','stability-adapter',1000,0,$now,$now,
                   'stability-line','stability-device',printf('Plant/Packaging/Fixture/%04d',value),'Measurement','normal','never'
            FROM n;
            """, cancellationToken, ("$now", now));
        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task DeleteTableIfExistsAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        System.Data.Common.DbTransaction transaction,
        string table,
        CancellationToken ct)
    {
        if (table.Length == 0 || table.Any(c => !(char.IsLetterOrDigit(c) || c == '_')))
            throw new ArgumentException("Testing reset table name is invalid.", nameof(table));

        await using var exists = connection.CreateCommand();
        exists.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
        exists.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name=$name LIMIT 1";
        exists.Parameters.AddWithValue("$name", table);
        if (await exists.ExecuteScalarAsync(ct) is null) return;

        await using var delete = connection.CreateCommand();
        delete.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
        delete.CommandText = $"DELETE FROM \"{table}\"";
        await delete.ExecuteNonQueryAsync(ct);
    }

    private static async Task ExecuteAsync(Microsoft.Data.Sqlite.SqliteConnection connection,
        System.Data.Common.DbTransaction transaction, string sql, CancellationToken ct,
        params (string Name, object Value)[] parameters)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = (Microsoft.Data.Sqlite.SqliteTransaction)transaction;
        command.CommandText = sql;
        foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
        await command.ExecuteNonQueryAsync(ct);
    }
}
