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

        -- OEE queries must compare legacy mixed-offset ISO timestamps by instant.
        -- This expression index preserves range-scan performance with julianday().
        CREATE INDEX IF NOT EXISTS IX_SensorData_TagId_JulianTimestamp
            ON SensorData (TagId, julianday(Timestamp));

        CREATE TABLE IF NOT EXISTS SyncStatus (
            TableName TEXT NOT NULL PRIMARY KEY,
            LastAcknowledgedId INTEGER NULL,
            LastAcknowledgedTimestamp TEXT NULL,
            LastSyncAttempt TEXT NULL,
            LastSyncSuccess INTEGER NOT NULL DEFAULT 0,
            LastError TEXT NULL,
            RetryState TEXT NOT NULL DEFAULT 'Waiting'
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
            security_version INTEGER NOT NULL DEFAULT 0,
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

        CREATE INDEX IF NOT EXISTS IX_alarm_events_JulianTime
            ON alarm_events (julianday(triggered_at), julianday(cleared_at));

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
            email TEXT NOT NULL DEFAULT '',
            phone TEXT NULL,
            manager_id INTEGER NULL,
            receive_alarm_emails INTEGER NOT NULL DEFAULT 1,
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

        -- C2 canonical industrial asset model. Stable IDs are relationships;
        -- names and computed display paths are never foreign keys.
        CREATE TABLE IF NOT EXISTS Sites (
            Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Description TEXT NOT NULL DEFAULT '',
            TimeZone TEXT NOT NULL DEFAULT 'UTC', Location TEXT NOT NULL DEFAULT '',
            Metadata TEXT NOT NULL DEFAULT '{}', CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS AssetTemplates (
            Id TEXT PRIMARY KEY, Name TEXT NOT NULL, Description TEXT NOT NULL DEFAULT '',
            AssetType TEXT NOT NULL DEFAULT '', Metadata TEXT NOT NULL DEFAULT '{}',
            CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL
        );
        CREATE TABLE IF NOT EXISTS AssetTemplateRoles (
            Id TEXT PRIMARY KEY, TemplateId TEXT NOT NULL, SemanticRole TEXT NOT NULL,
            Required INTEGER NOT NULL DEFAULT 0, Description TEXT NOT NULL DEFAULT '',
            Direction TEXT NOT NULL DEFAULT 'Read', EngineeringUnit TEXT NOT NULL DEFAULT '',
            DataType TEXT NOT NULL DEFAULT '', UNIQUE(TemplateId, SemanticRole),
            FOREIGN KEY(TemplateId) REFERENCES AssetTemplates(Id)
        );
        CREATE TABLE IF NOT EXISTS Assets (
            Id TEXT PRIMARY KEY, SiteId TEXT NOT NULL, ParentId TEXT NULL, Name TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '', AssetType TEXT NOT NULL DEFAULT 'Equipment',
            Criticality TEXT NOT NULL DEFAULT 'Normal', Manufacturer TEXT NOT NULL DEFAULT '',
            Model TEXT NOT NULL DEFAULT '', SerialNumber TEXT NOT NULL DEFAULT '',
            PhysicalLocation TEXT NOT NULL DEFAULT '', CommissionedAt TEXT NULL, TemplateId TEXT NULL,
            Metadata TEXT NOT NULL DEFAULT '{}', CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL,
            FOREIGN KEY(SiteId) REFERENCES Sites(Id), FOREIGN KEY(ParentId) REFERENCES Assets(Id),
            FOREIGN KEY(TemplateId) REFERENCES AssetTemplates(Id)
        );
        CREATE INDEX IF NOT EXISTS IX_Assets_Site_Parent ON Assets(SiteId, ParentId);
        CREATE TABLE IF NOT EXISTS IndustrialDevices (
            Id TEXT PRIMARY KEY, AssetId TEXT NULL, AdapterInstanceId TEXT NULL, Name TEXT NOT NULL,
            Description TEXT NOT NULL DEFAULT '', Protocol TEXT NOT NULL DEFAULT '',
            Manufacturer TEXT NOT NULL DEFAULT '', Model TEXT NOT NULL DEFAULT '',
            FirmwareVersion TEXT NOT NULL DEFAULT '', EndpointIdentity TEXT NOT NULL DEFAULT '',
            Metadata TEXT NOT NULL DEFAULT '{}', CreatedAt TEXT NOT NULL, UpdatedAt TEXT NOT NULL,
            FOREIGN KEY(AssetId) REFERENCES Assets(Id)
        );
        CREATE INDEX IF NOT EXISTS IX_IndustrialDevices_Asset ON IndustrialDevices(AssetId);
        CREATE TABLE IF NOT EXISTS data_routes (
            id TEXT PRIMARY KEY, name TEXT NOT NULL, type TEXT NOT NULL, enabled INTEGER NOT NULL DEFAULT 0,
            destination TEXT NOT NULL, username TEXT NULL, password TEXT NULL, use_tls INTEGER NOT NULL DEFAULT 0,
            ca_certificate_path TEXT NULL, client_certificate_path TEXT NULL, client_certificate_password TEXT NULL,
            tls_target_host TEXT NULL, check_certificate_revocation INTEGER NOT NULL DEFAULT 1,
            qos INTEGER NOT NULL DEFAULT 1, retain INTEGER NOT NULL DEFAULT 0, topic_template TEXT NOT NULL,
            selection_json TEXT NOT NULL DEFAULT '{}', mapping_json TEXT NOT NULL DEFAULT '{}',
            max_batch_size INTEGER NOT NULL DEFAULT 100, max_backlog INTEGER NOT NULL DEFAULT 10000,
            retry_seconds INTEGER NOT NULL DEFAULT 5, last_acknowledged_id INTEGER NOT NULL DEFAULT 0,
            created_at TEXT NOT NULL, configuration_version INTEGER NOT NULL DEFAULT 1,
            last_success TEXT NULL, last_failure TEXT NULL, last_error TEXT NULL,
            error_category TEXT NOT NULL DEFAULT 'None', next_retry TEXT NULL,
            delivered_count INTEGER NOT NULL DEFAULT 0, failed_count INTEGER NOT NULL DEFAULT 0,
            rejected_count INTEGER NOT NULL DEFAULT 0, dead_letter_count INTEGER NOT NULL DEFAULT 0
        );
        CREATE INDEX IF NOT EXISTS IX_data_routes_enabled ON data_routes(enabled, type);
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
        // --- Durable store-and-forward cursor and restart-safe health ---
        ("SyncStatus", "LastAcknowledgedId", "INTEGER NULL"),
        ("SyncStatus", "LastError", "TEXT NULL"),
        ("SyncStatus", "RetryState", "TEXT NOT NULL DEFAULT 'Waiting'"),

        ("Tags", "Address", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "DataType", "TEXT NOT NULL DEFAULT 'float'"),
        ("Tags", "Protocol", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "AdapterInstance", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "ScanRateMs", "INTEGER NOT NULL DEFAULT 0"),
        ("Tags", "Deadband", "REAL NOT NULL DEFAULT 0"),
        ("Tags", "AssetId", "TEXT NULL"),
        ("Tags", "DeviceId", "TEXT NULL"),
        ("Tags", "SemanticRole", "TEXT NULL"),
        ("Tags", "CanonicalPath", "TEXT NOT NULL DEFAULT ''"),
        ("Tags", "ScanClassId", "TEXT NULL"),
        ("Tags", "HistorianPolicyId", "TEXT NULL"),
        ("Tags", "StaleAfterMs", "INTEGER NULL"),
        ("Tags", "Metadata", "TEXT NOT NULL DEFAULT '{}'"),
        ("Tags", "ConfigurationVersion", "INTEGER NOT NULL DEFAULT 1"),
        ("Tags", "ConfigurationFingerprint", "TEXT NOT NULL DEFAULT ''"),

        // --- Hesaplanan etiketler ve yazma erişimi ---
        ("Tags", "IsCalculated", "INTEGER NOT NULL DEFAULT 0"),
        ("Tags", "Expression", "TEXT NOT NULL DEFAULT ''"),
        // AccessLevel: 0 = salt okunur, 1 = okuma/yazma. Yalnızca 1 yazma kabul eder.
        ("Tags", "Writable", "INTEGER NOT NULL DEFAULT 0"),

        // --- Phase 2.5: Alarm Shelving & Suppression ---
        ("alarm_events", "shelved_until", "TEXT NULL"),
        ("alarm_events", "shelved_by", "TEXT NULL"),
        ("alarm_events", "shelved_at", "TEXT NULL"),
        ("alarm_events", "shelved_reason", "TEXT NULL"),
        ("alarm_rules", "suppress_until", "TEXT NULL"),
        ("alarm_rules", "suppress_reason", "TEXT NULL"),
        ("alarm_rules", "suppressed_by", "TEXT NULL"),
        ("alarm_rules", "suppressed_at", "TEXT NULL"),
        ("alarm_rules", "suppression_source", "TEXT NULL"),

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

        // --- Genişletilmiş kullanıcı profili: iletişim, yönetici hiyerarşisi, bildirim tercihi ---
        ("users", "email", "TEXT NOT NULL DEFAULT ''"),
        ("users", "phone", "TEXT NULL"),
        ("users", "manager_id", "INTEGER NULL"),
        ("users", "receive_alarm_emails", "INTEGER NOT NULL DEFAULT 1"),
        ("users", "security_version", "INTEGER NOT NULL DEFAULT 0"),
        ("data_routes", "ca_certificate_path", "TEXT NULL"),
        ("data_routes", "client_certificate_path", "TEXT NULL"),
        ("data_routes", "client_certificate_password", "TEXT NULL"),
        ("data_routes", "tls_target_host", "TEXT NULL"),
        ("data_routes", "check_certificate_revocation", "INTEGER NOT NULL DEFAULT 1"),
        ("work_orders", "asset_id", "TEXT NULL"),

        // --- C8: canonical alarm metadata and deterministic legacy provenance ---
        ("alarm_rules", "description", "TEXT NOT NULL DEFAULT ''"),
        ("alarm_rules", "asset_id", "TEXT NULL"),
        ("alarm_rules", "semantic_role", "TEXT NULL"),
        ("alarm_rules", "priority", "INTEGER NOT NULL DEFAULT 500"),
        ("alarm_rules", "delay_on_seconds", "INTEGER NOT NULL DEFAULT 0"),
        ("alarm_rules", "delay_off_seconds", "INTEGER NOT NULL DEFAULT 0"),
        ("alarm_rules", "message", "TEXT NOT NULL DEFAULT ''"),
        ("alarm_rules", "ack_required", "INTEGER NOT NULL DEFAULT 1"),
        ("alarm_rules", "latched", "INTEGER NOT NULL DEFAULT 0"),
        ("alarm_rules", "configuration_version", "INTEGER NOT NULL DEFAULT 1"),
        ("alarm_rules", "archived_at", "TEXT NULL"),
        ("alarm_rules", "legacy_source", "TEXT NULL"),
        ("alarm_rules", "legacy_source_id", "TEXT NULL"),
        ("alarm_events", "asset_id_snapshot", "TEXT NULL"),
        ("alarm_events", "semantic_role_snapshot", "TEXT NULL"),
        ("alarm_events", "message_snapshot", "TEXT NOT NULL DEFAULT ''"),
        ("alarm_events", "unit_snapshot", "TEXT NOT NULL DEFAULT ''"),
        ("alarm_events", "quality_snapshot", "INTEGER NULL"),
        ("alarm_events", "legacy_source", "TEXT NULL"),
        ("alarm_events", "legacy_source_id", "TEXT NULL"),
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
        using var c5 = connection.CreateCommand();
        c5.CommandText = C5Schema;
        await c5.ExecuteNonQueryAsync(cancellationToken);
        using var c6 = connection.CreateCommand();
        c6.CommandText = C6Schema;
        await c6.ExecuteNonQueryAsync(cancellationToken);
        using var c8 = connection.CreateCommand();
        c8.CommandText = C8Schema;
        await c8.ExecuteNonQueryAsync(cancellationToken);
    }


    private const string C8Schema = """
        CREATE UNIQUE INDEX IF NOT EXISTS IX_alarm_rules_legacy_source ON alarm_rules(legacy_source,legacy_source_id) WHERE legacy_source IS NOT NULL;
        CREATE UNIQUE INDEX IF NOT EXISTS IX_alarm_events_legacy_source ON alarm_events(legacy_source,legacy_source_id) WHERE legacy_source IS NOT NULL;
        CREATE INDEX IF NOT EXISTS IX_alarm_events_tag_time ON alarm_events(tag_id,triggered_at DESC);
        CREATE INDEX IF NOT EXISTS IX_alarm_rules_asset_role ON alarm_rules(asset_id,semantic_role,is_enabled);

        -- AlarmRules/AlarmInstances were the original alarm engine. C8 imports them
        -- into alarm_rules/alarm_events, which are now the only runtime truth.
        INSERT OR IGNORE INTO alarm_rules
          (id,tag_id,name,severity,alarm_type,threshold_value,deadband,is_enabled,created_at,updated_at,
           description,delay_on_seconds,message,legacy_source,legacy_source_id)
        SELECT 'legacy-alarmrule-'||Id,TagId,Name,
          CASE WHEN Severity<=0 THEN 'Info' WHEN Severity>=2 THEN 'Critical' ELSE 'Warning' END,
          CASE Operator WHEN 'LessThan' THEN 'Low' WHEN 'LessThanOrEqual' THEN 'Low' WHEN 'Equals' THEN 'DigitalMatch' ELSE 'High' END,
          Threshold,abs(Hysteresis),Enabled,CreatedAt,UpdatedAt,Description,max(0,DelaySeconds),
          CASE WHEN trim(Description)<>'' THEN Description ELSE Name END,'AlarmRule',CAST(Id AS TEXT)
        FROM AlarmRules;

        INSERT OR IGNORE INTO alarm_events
          (rule_id,tag_id,rule_name,severity,alarm_type,state,value_at_trigger,threshold_value,triggered_at,
           cleared_at,acknowledged_at,acknowledged_by,last_occurrence_time,occurrence_count,message_snapshot,
           legacy_source,legacy_source_id)
        SELECT 'legacy-alarmrule-'||i.RuleId,i.TagId,i.RuleName,
          CASE WHEN i.Severity<=0 THEN 'Info' WHEN i.Severity>=2 THEN 'Critical' ELSE 'Warning' END,
          COALESCE((SELECT alarm_type FROM alarm_rules r WHERE r.id='legacy-alarmrule-'||i.RuleId),'High'),
          CASE WHEN i.ClearedAt IS NOT NULL AND i.AcknowledgedAt IS NOT NULL THEN 'ClearedAck'
               WHEN i.ClearedAt IS NOT NULL THEN 'ClearedUnack'
               WHEN i.AcknowledgedAt IS NOT NULL OR i.State='Acknowledged' THEN 'ActiveAck'
               ELSE 'ActiveUnack' END,
          i.TriggerValue,i.ThresholdValue,i.OccurredAt,i.ClearedAt,i.AcknowledgedAt,i.AcknowledgedBy,
          COALESCE(i.ClearedAt,i.OccurredAt),1,i.RuleName,'AlarmInstance',CAST(i.Id AS TEXT)
        FROM AlarmInstances i;
        """;
    private const string C6Schema = """
        CREATE TABLE IF NOT EXISTS scada_screens(id TEXT PRIMARY KEY,name TEXT NOT NULL,description TEXT NOT NULL DEFAULT '',type TEXT NOT NULL,canvas_width INTEGER NOT NULL DEFAULT 1920,canvas_height INTEGER NOT NULL DEFAULT 1080,lifecycle TEXT NOT NULL DEFAULT 'Draft',draft_revision INTEGER NOT NULL DEFAULT 1,published_revision INTEGER NULL,created_at TEXT NOT NULL,updated_at TEXT NOT NULL,published_at TEXT NULL,published_by TEXT NULL,metadata_json TEXT NOT NULL DEFAULT '{}');
        CREATE TABLE IF NOT EXISTS scada_screen_revisions(screen_id TEXT NOT NULL,revision INTEGER NOT NULL,lifecycle TEXT NOT NULL,document_json TEXT NOT NULL,fingerprint TEXT NOT NULL,changed_by TEXT NOT NULL,change_summary TEXT NOT NULL,changed_at TEXT NOT NULL,previous_published_revision INTEGER NULL,PRIMARY KEY(screen_id,revision),FOREIGN KEY(screen_id) REFERENCES scada_screens(id));
        CREATE TABLE IF NOT EXISTS scada_templates(id TEXT PRIMARY KEY,name TEXT NOT NULL,kind TEXT NOT NULL,draft_revision INTEGER NOT NULL,published_revision INTEGER NULL,document_json TEXT NOT NULL,updated_at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS scada_template_revisions(template_id TEXT NOT NULL,revision INTEGER NOT NULL,kind TEXT NOT NULL,document_json TEXT NOT NULL,fingerprint TEXT NOT NULL,changed_by TEXT NOT NULL,changed_at TEXT NOT NULL,PRIMARY KEY(template_id,revision),FOREIGN KEY(template_id) REFERENCES scada_templates(id));
        CREATE INDEX IF NOT EXISTS IX_scada_revisions_screen ON scada_screen_revisions(screen_id,revision DESC);
        CREATE INDEX IF NOT EXISTS IX_scada_templates_kind ON scada_templates(kind,name);
        INSERT OR IGNORE INTO scada_screens(id,name,description,type,canvas_width,canvas_height,lifecycle,draft_revision,published_revision,created_at,updated_at,published_at,published_by,metadata_json)
          SELECT id,name,'Migrated C5 layout',type,1920,1080,'Published',1,1,updated_at,updated_at,updated_at,'legacy-migration','{}' FROM scada_layouts;
        INSERT OR IGNORE INTO scada_screen_revisions(screen_id,revision,lifecycle,document_json,fingerprint,changed_by,change_summary,changed_at,previous_published_revision)
          SELECT id,1,'Published',CASE WHEN substr(ltrim(layout_json),1,1)='[' THEN '{"widgets":'||layout_json||'}' ELSE layout_json END,lower(hex(randomblob(32))),'legacy-migration','Initial published revision migrated from C5',updated_at,NULL FROM scada_layouts;
        """;

    private const string C5Schema = """
        CREATE TABLE IF NOT EXISTS ScanClasses(Id TEXT PRIMARY KEY,Name TEXT NOT NULL UNIQUE,IntervalMs INTEGER NULL,TimeoutMs INTEGER NOT NULL,Priority INTEGER NOT NULL,Enabled INTEGER NOT NULL,EventDriven INTEGER NOT NULL,Description TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS HistorianPolicies(Id TEXT PRIMARY KEY,Name TEXT NOT NULL UNIQUE,Mode TEXT NOT NULL,Enabled INTEGER NOT NULL,DeadbandOverride REAL NULL,MinimumIntervalMs INTEGER NULL,QualityAcceptance TEXT NOT NULL,Description TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS TagConfigurationRevisions(Id INTEGER PRIMARY KEY AUTOINCREMENT,BatchId TEXT NOT NULL,TagId TEXT NOT NULL,Actor TEXT NOT NULL,ChangedAt TEXT NOT NULL,Source TEXT NOT NULL,Operation TEXT NOT NULL,PreviousFingerprint TEXT NOT NULL,NewFingerprint TEXT NOT NULL,Summary TEXT NOT NULL,Reason TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS TagEngineeringBatches(Id TEXT PRIMARY KEY,Source TEXT NOT NULL,Actor TEXT NOT NULL,CreatedAt TEXT NOT NULL,Fingerprint TEXT NOT NULL,ChangeCount INTEGER NOT NULL,Summary TEXT NOT NULL,Reason TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS IX_Tags_CanonicalPath ON Tags(CanonicalPath);
        CREATE INDEX IF NOT EXISTS IX_Tags_EngineeringFilters ON Tags(AssetId,DeviceId,AdapterInstance,Protocol,SemanticRole,Enabled);
        CREATE INDEX IF NOT EXISTS IX_TagRevisions_TagId ON TagConfigurationRevisions(TagId,ChangedAt);
        INSERT OR IGNORE INTO ScanClasses VALUES('fast','Fast',250,500,10,1,0,'Fast polling');
        INSERT OR IGNORE INTO ScanClasses VALUES('normal','Normal',1000,1000,50,1,0,'Default acquisition');
        INSERT OR IGNORE INTO ScanClasses VALUES('slow','Slow',5000,3000,70,1,0,'Slow-changing process values');
        INSERT OR IGNORE INTO ScanClasses VALUES('very-slow','VerySlow',30000,5000,90,1,0,'Very slow acquisition');
        INSERT OR IGNORE INTO ScanClasses VALUES('event-driven','EventDriven',NULL,1000,20,1,1,'Subscription/event driven acquisition');
        INSERT OR IGNORE INTO HistorianPolicies VALUES('none','None','None',0,NULL,NULL,'None','No history');
        INSERT OR IGNORE INTO HistorianPolicies VALUES('on-change','OnChange','OnChange',1,NULL,NULL,'GoodAndUncertain','Record changes');
        INSERT OR IGNORE INTO HistorianPolicies VALUES('periodic','Periodic','Periodic',1,NULL,1000,'GoodOnly','Periodic history');
        INSERT OR IGNORE INTO HistorianPolicies VALUES('always','Always','Always',1,NULL,NULL,'GoodAndUncertain','Existing behavior');
        UPDATE Tags SET ScanClassId=CASE WHEN ScanRateMs=0 THEN CASE WHEN lower(Protocol) LIKE '%opc%' THEN 'event-driven' ELSE 'normal' END WHEN ScanRateMs<=250 THEN 'fast' WHEN ScanRateMs<=1000 THEN 'normal' WHEN ScanRateMs<=5000 THEN 'slow' ELSE 'very-slow' END WHERE ScanClassId IS NULL;
        UPDATE Tags SET HistorianPolicyId='always' WHERE HistorianPolicyId IS NULL;
        """;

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
