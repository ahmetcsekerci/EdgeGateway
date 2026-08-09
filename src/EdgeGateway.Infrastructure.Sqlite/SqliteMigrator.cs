namespace EdgeGateway.Infrastructure.Sqlite;

/// <summary>
/// Başlangıçta çalıştırılan basit şema/migration betiği çalıştırıcısı.
/// <c>SensorData</c>, <c>SyncStatus</c>, <c>Tags</c>, <c>AlarmRules</c>
/// ve <c>AlarmInstances</c> tablolarını (varsa dokunmadan) oluşturur.
/// </summary>
public sealed class SqliteMigrator
{
    private const string SchemaScript = """
        PRAGMA journal_mode=WAL;

        CREATE TABLE IF NOT EXISTS SensorData (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TagId TEXT NOT NULL,
            Timestamp TEXT NOT NULL,
            Value REAL NOT NULL,
            Quality INTEGER NOT NULL,
            CreatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_SensorData_TagId_Timestamp
            ON SensorData (TagId, Timestamp);

        CREATE INDEX IF NOT EXISTS IX_SensorData_Timestamp
            ON SensorData (Timestamp);

        CREATE TABLE IF NOT EXISTS SyncStatus (
            TableName TEXT NOT NULL PRIMARY KEY,
            LastAcknowledgedTimestamp TEXT NULL,
            LastSyncAttempt TEXT NULL,
            LastSyncSuccess INTEGER NOT NULL DEFAULT 0
        );

        CREATE TABLE IF NOT EXISTS Tags (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TagId TEXT NOT NULL UNIQUE,
            Name TEXT NOT NULL DEFAULT '',
            Description TEXT NOT NULL DEFAULT '',
            Unit TEXT NOT NULL DEFAULT '',
            Enabled INTEGER NOT NULL DEFAULT 1,
            Address TEXT NOT NULL DEFAULT '',
            DataType TEXT NOT NULL DEFAULT 'float',
            Protocol TEXT NOT NULL DEFAULT '',
            AdapterInstance TEXT NOT NULL DEFAULT '',
            ScanRateMs INTEGER NOT NULL DEFAULT 0,
            Deadband REAL NOT NULL DEFAULT 0,
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_Tags_TagId
            ON Tags (TagId);

        -- Çok-cihazlı mimari: kalıcı adaptör örnekleri (PLC/sayaç/broker başına bir kayıt).
        -- id, etiketlerin AdapterInstance (adapter_id) alanıyla eşleşir.
        CREATE TABLE IF NOT EXISTS adapter_instances (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL DEFAULT '',
            protocol TEXT NOT NULL DEFAULT '',
            host TEXT NOT NULL DEFAULT '',
            port INTEGER NOT NULL DEFAULT 0,
            slave_id INTEGER NOT NULL DEFAULT 1,
            polling_interval_ms INTEGER NOT NULL DEFAULT 1000,
            enabled INTEGER NOT NULL DEFAULT 1,
            security_policy TEXT NOT NULL DEFAULT 'None',
            auth_mode TEXT NOT NULL DEFAULT 'Anonymous',
            topic_filter TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL
        );

        CREATE TABLE IF NOT EXISTS AlarmRules (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            TagId TEXT NOT NULL,
            Name TEXT NOT NULL DEFAULT '',
            ConditionType TEXT NOT NULL DEFAULT 'Threshold',
            Operator TEXT NOT NULL DEFAULT 'GreaterThan',
            Threshold REAL NOT NULL DEFAULT 0,
            Hysteresis REAL NOT NULL DEFAULT 0,
            DelaySeconds INTEGER NOT NULL DEFAULT 0,
            Severity INTEGER NOT NULL DEFAULT 1,
            Enabled INTEGER NOT NULL DEFAULT 1,
            Description TEXT NOT NULL DEFAULT '',
            CreatedAt TEXT NOT NULL,
            UpdatedAt TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_AlarmRules_TagId
            ON AlarmRules (TagId);

        CREATE TABLE IF NOT EXISTS AlarmInstances (
            Id INTEGER PRIMARY KEY AUTOINCREMENT,
            RuleId INTEGER NOT NULL,
            TagId TEXT NOT NULL,
            RuleName TEXT NOT NULL DEFAULT '',
            Severity INTEGER NOT NULL DEFAULT 1,
            State TEXT NOT NULL DEFAULT 'Active',
            TriggerValue REAL NOT NULL DEFAULT 0,
            ThresholdValue REAL NOT NULL DEFAULT 0,
            OccurredAt TEXT NOT NULL,
            AcknowledgedAt TEXT NULL,
            AcknowledgedBy TEXT NULL,
            ClearedAt TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_AlarmInstances_State_Severity
            ON AlarmInstances (State, Severity);

        -- ================= SCADA / HMI =================

        -- Kaydedilmiş süreç ekranları ve yönetici panoları.
        CREATE TABLE IF NOT EXISTS scada_layouts (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            type TEXT NOT NULL DEFAULT 'scada_process',
            is_default INTEGER NOT NULL DEFAULT 0,
            layout_json TEXT NOT NULL DEFAULT '[]',
            updated_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_scada_layouts_type
            ON scada_layouts (type, is_default);

        -- SCADA alarm kuralları (HighHigh / High / Low / LowLow / DigitalMatch).
        CREATE TABLE IF NOT EXISTS alarm_rules (
            id TEXT PRIMARY KEY,
            tag_id TEXT NOT NULL,
            name TEXT NOT NULL DEFAULT '',
            severity TEXT NOT NULL DEFAULT 'Warning',
            alarm_type TEXT NOT NULL DEFAULT 'High',
            threshold_value REAL NOT NULL DEFAULT 0,
            deadband REAL NOT NULL DEFAULT 0,
            is_enabled INTEGER NOT NULL DEFAULT 1,
            notify_email INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_alarm_rules_tag
            ON alarm_rules (tag_id, is_enabled);

        -- Tetiklenmiş alarm olayları ve onay yaşam döngüsü.
        CREATE TABLE IF NOT EXISTS alarm_events (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            rule_id TEXT NOT NULL,
            tag_id TEXT NOT NULL,
            rule_name TEXT NOT NULL DEFAULT '',
            severity TEXT NOT NULL DEFAULT 'Warning',
            alarm_type TEXT NOT NULL DEFAULT 'High',
            state TEXT NOT NULL DEFAULT 'ActiveUnack',
            value_at_trigger REAL NOT NULL DEFAULT 0,
            threshold_value REAL NOT NULL DEFAULT 0,
            triggered_at TEXT NOT NULL,
            cleared_at TEXT NULL,
            acknowledged_at TEXT NULL,
            acknowledged_by TEXT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_alarm_events_state
            ON alarm_events (state, triggered_at DESC);

        CREATE INDEX IF NOT EXISTS IX_alarm_events_rule
            ON alarm_events (rule_id, state);

        -- SMTP ayarları (tek satır: id = 1).
        CREATE TABLE IF NOT EXISTS smtp_settings (
            id INTEGER PRIMARY KEY CHECK (id = 1),
            host TEXT NOT NULL DEFAULT '',
            port INTEGER NOT NULL DEFAULT 587,
            use_ssl INTEGER NOT NULL DEFAULT 1,
            encryption_mode TEXT NOT NULL DEFAULT 'Auto',
            allow_self_signed INTEGER NOT NULL DEFAULT 0,
            require_auth INTEGER NOT NULL DEFAULT 1,
            timeout_seconds INTEGER NOT NULL DEFAULT 10,
            username TEXT NOT NULL DEFAULT '',
            password_encrypted TEXT NOT NULL DEFAULT '',
            from_email TEXT NOT NULL DEFAULT '',
            from_name TEXT NOT NULL DEFAULT 'EdgeGateway',
            recipients TEXT NOT NULL DEFAULT '',
            enabled INTEGER NOT NULL DEFAULT 0
        );

        INSERT OR IGNORE INTO smtp_settings (id) VALUES (1);

        -- Etiket yazma (kontrol komutu) denetim izi.
        -- Endüstriyel güvenlik gereği HER yazma denemesi, başarısız olanlar dâhil kaydedilir.
        CREATE TABLE IF NOT EXISTS tag_write_logs (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            tag_id TEXT NOT NULL,
            node_id TEXT NOT NULL DEFAULT '',
            old_value REAL NULL,
            new_value REAL NOT NULL,
            user_id TEXT NOT NULL DEFAULT 'operator',
            status TEXT NOT NULL DEFAULT 'Success',
            error_message TEXT NULL,
            timestamp TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_tag_write_logs_tag
            ON tag_write_logs (tag_id, timestamp DESC);

        CREATE INDEX IF NOT EXISTS IX_tag_write_logs_time
            ON tag_write_logs (timestamp DESC);

        -- Kiosk / çalışma zamanı gösterim profilleri (tekli ekran veya karusel).
        CREATE TABLE IF NOT EXISTS kiosk_configs (
            id TEXT PRIMARY KEY,
            name TEXT NOT NULL,
            mode TEXT NOT NULL DEFAULT 'single',
            layout_type TEXT NOT NULL DEFAULT 'scada_process',
            layout_ids TEXT NOT NULL DEFAULT '[]',
            rotation_interval_seconds INTEGER NOT NULL DEFAULT 10,
            is_default INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_kiosk_configs_default
            ON kiosk_configs (layout_type, is_default);

        -- Kullanıcı hesapları (RBAC). password_hash: PBKDF2 biçimi
        -- "pbkdf2$<iter>$<saltB64>$<hashB64>". role: admin|supervisor|operator|viewer.
        CREATE TABLE IF NOT EXISTS users (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            username TEXT NOT NULL UNIQUE,
            password_hash TEXT NOT NULL,
            full_name TEXT NOT NULL DEFAULT '',
            role TEXT NOT NULL DEFAULT 'viewer',
            enabled INTEGER NOT NULL DEFAULT 1,
            last_login TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_users_username ON users (username);

        -- Bakım iş emirleri (work orders / tickets). Elle veya alarm tetiğiyle
        -- oluşturulur. triggered_by_alarm_id doluysa bağlı alarm olayına referans.
        CREATE TABLE IF NOT EXISTS work_orders (
            id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            description TEXT NOT NULL DEFAULT '',
            priority TEXT NOT NULL DEFAULT 'Medium',
            status TEXT NOT NULL DEFAULT 'Open',
            assigned_to_user_id TEXT NULL,
            triggered_by_alarm_id TEXT NULL,
            resolution_notes TEXT NULL,
            due_date TEXT NULL,
            created_at TEXT NOT NULL,
            updated_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_work_orders_status ON work_orders (status, priority);
        CREATE INDEX IF NOT EXISTS IX_work_orders_assigned ON work_orders (assigned_to_user_id);

        -- İş emri zaman çizelgesi denetim geçmişi (Phase 5 refinement).
        CREATE TABLE IF NOT EXISTS work_order_history (
            id TEXT PRIMARY KEY,
            work_order_id TEXT NOT NULL,
            actor_user_id TEXT NOT NULL DEFAULT 'system',
            actor_name TEXT NOT NULL DEFAULT '',
            action TEXT NOT NULL,
            from_status TEXT NULL,
            to_status TEXT NULL,
            comments TEXT NULL,
            created_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_wo_history_wo ON work_order_history (work_order_id, created_at);

        -- Uygulama-içi bildirimler (üst çubuk zil merkezi).
        CREATE TABLE IF NOT EXISTS notifications (
            id TEXT PRIMARY KEY,
            user_id TEXT NOT NULL,
            title TEXT NOT NULL,
            message TEXT NOT NULL DEFAULT '',
            type TEXT NOT NULL DEFAULT 'info',
            is_acknowledged INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL
        );

        CREATE INDEX IF NOT EXISTS IX_notifications_user
            ON notifications (user_id, is_acknowledged, created_at);

        -- ================= SBO (Select-Before-Operate) ISA-101 Denetim İzi =================
        -- Endüstriyel güvenlik standardı: kritik kontrol komutları iki aşamalı onay gerektirir.
        -- state: Pending (seçildi) → Approved (onaylandı, yürütülebilir) → Executed (yürütüldü)
        --        → Cancelled (iptal) → Expired (zaman aşımı)
        CREATE TABLE IF NOT EXISTS sbo_audit_log (
            id TEXT PRIMARY KEY,
            tag_id TEXT NOT NULL,
            user_id TEXT NOT NULL DEFAULT 'operator',
            user_name TEXT NOT NULL DEFAULT '',
            session_id TEXT NOT NULL DEFAULT '',
            target_value REAL NOT NULL,
            old_value REAL NULL,
            state TEXT NOT NULL DEFAULT 'Pending',
            created_at TEXT NOT NULL,
            confirmed_at TEXT NULL,
            executed_at TEXT NULL,
            cancelled_at TEXT NULL,
            expires_at TEXT NOT NULL,
            executed_by TEXT NULL,
            cancelled_by TEXT NULL,
            failure_reason TEXT NULL,
            signature TEXT NOT NULL DEFAULT ''
        );

        CREATE INDEX IF NOT EXISTS IX_sbo_audit_tag
            ON sbo_audit_log (tag_id, created_at DESC);

        CREATE INDEX IF NOT EXISTS IX_sbo_audit_state
            ON sbo_audit_log (state, expires_at);

        CREATE INDEX IF NOT EXISTS IX_sbo_audit_session
            ON sbo_audit_log (session_id);
        """;


    private readonly ISqliteConnectionFactory _connectionFactory;

    public SqliteMigrator(ISqliteConnectionFactory connectionFactory)
    {
        _connectionFactory = connectionFactory;
    }

    /// <summary>
    /// Mevcut veritabanlarına sonradan eklenen sütunlar.
    /// <c>CREATE TABLE IF NOT EXISTS</c> var olan tabloyu değiştirmediğinden,
    /// eski kurulumlar bu ALTER adımlarıyla yükseltilir.
    /// </summary>
    private static readonly (string Table, string Column, string Definition)[] ColumnMigrations =
    [
        ("Tags", "Address", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "DataType", "TEXT NOT NULL DEFAULT 'float'"),
        ("Tags", "Protocol", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "AdapterInstance", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "ScanRateMs", "INTEGER NOT NULL DEFAULT 0"),
        ("Tags", "Deadband", "REAL NOT NULL DEFAULT 0"),

        // --- Hesaplanan etiketler ve yazma erişimi ---
        ("Tags", "IsCalculated", "INTEGER NOT NULL DEFAULT 0"),
        ("Tags", "Expression", "TEXT NOT NULL DEFAULT ''"),
        // AccessLevel: 0 = salt okunur, 1 = okuma/yazma. Yalnızca 1 yazma kabul eder.
        ("Tags", "Writable", "INTEGER NOT NULL DEFAULT 0"),

        // --- Phase 2.5: Alarm Shelving & Suppression ---
        ("alarm_events", "shelved_until", "TEXT NULL"),
        ("alarm_events", "shelved_by", "TEXT NULL"),
        ("alarm_events", "shelved_reason", "TEXT NULL"),
        ("alarm_rules", "suppress_until", "TEXT NULL"),
        ("alarm_rules", "suppress_reason", "TEXT NULL"),

        // --- Phase 5: Alarm → İş emri otomatik tetiği ---
        ("alarm_rules", "auto_create_work_order", "INTEGER NOT NULL DEFAULT 0"),

        // --- Phase 5 refinement: etiket ölçekleme (raw → scaled) alanları ---
        ("Tags", "RawMin", "REAL NULL"),
        ("Tags", "RawMax", "REAL NULL"),
        ("Tags", "ScaledMin", "REAL NULL"),
        ("Tags", "ScaledMax", "REAL NULL"),

        // --- SMTP motoru yükseltmesi: esnek şifreleme & relay desteği ---
        ("smtp_settings", "encryption_mode", "TEXT NOT NULL DEFAULT 'Auto'"),
        ("smtp_settings", "allow_self_signed", "INTEGER NOT NULL DEFAULT 0"),
        ("smtp_settings", "require_auth", "INTEGER NOT NULL DEFAULT 1"),
        ("smtp_settings", "timeout_seconds", "INTEGER NOT NULL DEFAULT 10"),

        // --- ISA-18.2: Alarm titreşim bastırma & yaşam döngüsü izleme ---
        ("alarm_events", "last_occurrence_time", "TEXT NULL"),
        ("alarm_events", "occurrence_count", "INTEGER NOT NULL DEFAULT 1"),

        // --- ISA-18.2: İş emri kural düzeyinde tekilleştirme ---
        ("work_orders", "alarm_rule_id", "TEXT NULL"),

        // --- Phase 1: Legacy AlarmInstances shelving & suppression (ISA-18.2) ---
        ("AlarmInstances", "ShelvedUntil", "TEXT NULL"),
        ("AlarmInstances", "ShelvedBy", "TEXT NULL"),
        ("AlarmInstances", "ShelvedReason", "TEXT NULL"),
        ("AlarmInstances", "SuppressedUntil", "TEXT NULL"),
        ("AlarmInstances", "SuppressedReason", "TEXT NULL"),
    ];

    /// <summary>Şema betiğini çalıştırarak tabloları ve indeksleri oluşturur.</summary>
    public async Task MigrateAsync(CancellationToken cancellationToken = default)
    {
        using var connection = _connectionFactory.CreateConnection();
        connection.Open();

        using (var command = connection.CreateCommand())
        {
            command.CommandText = SchemaScript;
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await ApplyColumnMigrationsAsync(connection, cancellationToken);
        await PurgeLegacyDummyDataAsync(connection, cancellationToken);
    }

    /// <summary>
    /// TEK SEFERLİK temiz sayfa: eski jenerik simülatör (opc-plc / modbus-sim / mqtt-sim)
    /// tarafından üretilmiş dummy etiketleri (HR40001, i=32852, ns=2;i=6095, sensors/*,
    /// edge/telemetry/* …) ve bunların telemetri/alarm kayıtlarını temizler. Yeni "Plant.*",
    /// "EM_*"/"VFD_*" ve "plant/*" etiketlerine DOKUNMAZ. schema_meta işaretiyle korunarak
    /// yalnızca bir kez çalışır.
    /// </summary>
    private static async Task PurgeLegacyDummyDataAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        using (var meta = connection.CreateCommand())
        {
            meta.CommandText = "CREATE TABLE IF NOT EXISTS schema_meta (key TEXT PRIMARY KEY, value TEXT);";
            await meta.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var check = connection.CreateCommand())
        {
            check.CommandText = "SELECT 1 FROM schema_meta WHERE key = 'plant_reset_v1';";
            if (await check.ExecuteScalarAsync(cancellationToken) is not null)
            {
                return; // Zaten uygulanmış.
            }
        }

        // Dummy etiket imzaları: yeni plant etiketleri (ns=…;s=Plant.*, EM_/VFD_/…, plant/*)
        // bu koşulların DIŞINDA kalır ve korunur.
        const string dummyTagPredicate = """
            (Protocol = 'opcua' COLLATE NOCASE AND TagId NOT LIKE 'ns=%;s=Plant.%')
            OR (Protocol = 'modbus' COLLATE NOCASE AND TagId LIKE 'HR%')
            OR (Protocol = 'mqtt' COLLATE NOCASE AND TagId NOT LIKE 'plant/%')
            """;

        var statements = new[]
        {
            // 1) Dummy etiketlerin ham telemetrisi.
            $"DELETE FROM SensorData WHERE TagId IN (SELECT TagId FROM Tags WHERE {dummyTagPredicate});",
            // 2) Tag satırı olmayan yetim dummy telemetri (açık desenler).
            """
            DELETE FROM SensorData WHERE
                TagId LIKE 'HR%' OR TagId LIKE 'i=%' OR TagId LIKE 'ns=%;i=%'
                OR TagId LIKE 'ns=%;g=%' OR TagId LIKE 'ns=%;b=%' OR TagId LIKE 'ns=3;s=%'
                OR TagId LIKE 'sensors/%' OR TagId LIKE 'edge/telemetry/%'
                OR TagId LIKE 'spBv1.0/%' OR TagId LIKE 'line1/%';
            """,
            // 3) Dummy etiketlere bağlı alarm olayları ve yazma denetim kayıtları (bayat).
            $"DELETE FROM alarm_events WHERE tag_id IN (SELECT TagId FROM Tags WHERE {dummyTagPredicate});",
            $"DELETE FROM tag_write_logs WHERE tag_id IN (SELECT TagId FROM Tags WHERE {dummyTagPredicate});",
            // 4) Dummy etiket tanımları.
            $"DELETE FROM Tags WHERE {dummyTagPredicate};",
        };

        var totalDeleted = 0;
        foreach (var sql in statements)
        {
            using var cmd = connection.CreateCommand();
            cmd.CommandText = sql;
            totalDeleted += await cmd.ExecuteNonQueryAsync(cancellationToken);
        }

        using (var mark = connection.CreateCommand())
        {
            mark.CommandText =
                "INSERT INTO schema_meta (key, value) VALUES ('plant_reset_v1', datetime('now'));";
            await mark.ExecuteNonQueryAsync(cancellationToken);
        }

        Console.WriteLine(
            $"[migrator] Clean slate: purged legacy dummy tags/telemetry ({totalDeleted} rows) — plant tags preserved.");
    }

    /// <summary>Eksik sütunları tespit edip ekler (idempotent).</summary>
    private static async Task ApplyColumnMigrationsAsync(
        Microsoft.Data.Sqlite.SqliteConnection connection,
        CancellationToken cancellationToken)
    {
        foreach (var group in ColumnMigrations.GroupBy(m => m.Table))
        {
            var existing = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            using (var pragma = connection.CreateCommand())
            {
                pragma.CommandText = $"PRAGMA table_info({group.Key});";
                using var reader = await pragma.ExecuteReaderAsync(cancellationToken);
                while (await reader.ReadAsync(cancellationToken))
                {
                    // PRAGMA table_info sütunları: cid, name, type, notnull, dflt_value, pk
                    existing.Add(reader.GetString(1));
                }
            }

            foreach (var (table, column, definition) in group)
            {
                if (existing.Contains(column))
                {
                    continue;
                }

                using var alter = connection.CreateCommand();
                alter.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {definition};";
                await alter.ExecuteNonQueryAsync(cancellationToken);
            }
        }
    }
}