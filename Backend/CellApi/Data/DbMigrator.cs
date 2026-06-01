using Dapper;
using Microsoft.Extensions.Logging;

namespace CellApi.Data;

public static class DbMigrator
{
    public static async Task RunAsync(DbConnectionFactory db, ILogger? logger = null)
    {
        using var conn = db.CreateConnection();

        var steps = new (string name, string sql)[]
        {
            ("garantias_table", @"
                CREATE TABLE IF NOT EXISTS garantias (
                    id                   INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_garantia      VARCHAR(20),
                    tipo                 VARCHAR(20)   NOT NULL DEFAULT 'venta',
                    referencia_id        INTEGER       NOT NULL DEFAULT 0,
                    cliente_id           INTEGER       NOT NULL REFERENCES clientes(id),
                    producto_descripcion VARCHAR(300)  NOT NULL,
                    fecha_inicio         TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_fin            TIMESTAMP     NOT NULL,
                    meses                INTEGER       NOT NULL DEFAULT 12,
                    estado               VARCHAR(20)   NOT NULL DEFAULT 'activa',
                    observaciones        TEXT,
                    fecha_creacion       TIMESTAMP     NOT NULL DEFAULT NOW(),
                    CONSTRAINT uq_garantias_numero  UNIQUE (numero_garantia),
                    CONSTRAINT chk_garantias_tipo   CHECK (tipo   IN ('venta','reparacion')),
                    CONSTRAINT chk_garantias_estado CHECK (estado IN ('activa','reclamada','vencida','anulada'))
                )"),

            ("garantias_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_garantias_cliente   ON garantias (cliente_id);
                CREATE INDEX IF NOT EXISTS idx_garantias_estado    ON garantias (estado);
                CREATE INDEX IF NOT EXISTS idx_garantias_fecha_fin ON garantias (fecha_fin)"),

            ("caja_sesiones_table", @"
                CREATE TABLE IF NOT EXISTS caja_sesiones (
                    id                INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_sesion     VARCHAR(20),
                    fecha_apertura    TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_cierre      TIMESTAMP,
                    efectivo_apertura NUMERIC(10,2) NOT NULL DEFAULT 0,
                    efectivo_cierre   NUMERIC(10,2),
                    total_efectivo    NUMERIC(10,2) NOT NULL DEFAULT 0,
                    total_tarjeta     NUMERIC(10,2) NOT NULL DEFAULT 0,
                    total_otros       NUMERIC(10,2) NOT NULL DEFAULT 0,
                    diferencia        NUMERIC(10,2),
                    estado            VARCHAR(20)   NOT NULL DEFAULT 'abierta',
                    usuario_apertura  VARCHAR(150),
                    usuario_cierre    VARCHAR(150),
                    observaciones     TEXT,
                    fecha_creacion    TIMESTAMP     NOT NULL DEFAULT NOW(),
                    CONSTRAINT chk_caja_estado CHECK (estado IN ('abierta','cerrada'))
                )"),

            ("caja_sesiones_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_caja_sesiones_estado ON caja_sesiones (estado);
                CREATE INDEX IF NOT EXISTS idx_caja_sesiones_fecha  ON caja_sesiones (fecha_apertura DESC)"),

            ("caja_movimientos_table", @"
                CREATE TABLE IF NOT EXISTS caja_movimientos (
                    id              INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    sesion_id       INTEGER       NOT NULL REFERENCES caja_sesiones(id) ON DELETE CASCADE,
                    tipo            VARCHAR(20)   NOT NULL DEFAULT 'entrada',
                    concepto        VARCHAR(300)  NOT NULL,
                    importe         NUMERIC(10,2) NOT NULL DEFAULT 0,
                    metodo_pago     VARCHAR(50),
                    referencia_tipo VARCHAR(50),
                    referencia_id   INTEGER,
                    usuario         VARCHAR(150),
                    fecha           TIMESTAMP     NOT NULL DEFAULT NOW(),
                    CONSTRAINT chk_caja_mov_tipo CHECK (tipo IN ('entrada','salida','venta','devolucion'))
                )"),

            ("caja_movimientos_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_caja_mov_sesion ON caja_movimientos (sesion_id);
                CREATE INDEX IF NOT EXISTS idx_caja_mov_fecha  ON caja_movimientos (fecha DESC)"),

            ("fn_numero_sesion_caja", @"
                CREATE OR REPLACE FUNCTION generar_numero_sesion_caja()
                RETURNS VARCHAR AS $$
                DECLARE
                    v_anio      INTEGER := EXTRACT(YEAR FROM NOW())::INTEGER;
                    v_secuencia INTEGER;
                BEGIN
                    v_secuencia := get_next_numero('caja_sesion', v_anio);
                    RETURN 'S-' || v_anio::TEXT || LPAD(v_secuencia::TEXT, 4, '0');
                END;
                $$ LANGUAGE plpgsql"),

            ("reparacion_imagenes_table", @"
                CREATE TABLE IF NOT EXISTS reparacion_imagenes (
                    id             INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    reparacion_id  INTEGER      NOT NULL REFERENCES reparaciones(id) ON DELETE CASCADE,
                    ruta_imagen    VARCHAR(500) NOT NULL,
                    nombre_archivo VARCHAR(300),
                    fecha          TIMESTAMP    NOT NULL DEFAULT NOW()
                )"),

            ("reparacion_imagenes_index", @"
                CREATE INDEX IF NOT EXISTS idx_rep_imagenes_reparacion ON reparacion_imagenes (reparacion_id)"),

            ("col_reparaciones_solucion",
                "ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS solucion TEXT"),

            ("col_reparaciones_recordatorio",
                "ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS recordatorio_enviado BOOLEAN NOT NULL DEFAULT false"),

            ("col_clientes_email_nullable",
                "ALTER TABLE clientes ALTER COLUMN email DROP NOT NULL"),

            ("citas_table", @"
                CREATE TABLE IF NOT EXISTS citas (
                    id             INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_cita    VARCHAR(20),
                    cliente_id     INTEGER NOT NULL REFERENCES clientes(id),
                    fecha_hora     TIMESTAMP NOT NULL,
                    servicio       VARCHAR(50) NOT NULL DEFAULT 'diagnostico',
                    notas          TEXT,
                    notas_internas TEXT,
                    estado         VARCHAR(20) NOT NULL DEFAULT 'pendiente',
                    fecha_creacion TIMESTAMP NOT NULL DEFAULT NOW(),
                    CONSTRAINT uq_citas_numero  UNIQUE (numero_cita),
                    CONSTRAINT chk_citas_estado CHECK (estado IN ('pendiente','confirmada','completada','cancelada'))
                )"),

            ("citas_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_citas_cliente    ON citas (cliente_id);
                CREATE INDEX IF NOT EXISTS idx_citas_fecha_hora ON citas (fecha_hora DESC);
                CREATE INDEX IF NOT EXISTS idx_citas_estado     ON citas (estado)"),
        };

        foreach (var (name, sql) in steps)
        {
            try
            {
                await conn.ExecuteAsync(sql);
                logger?.LogInformation("[DbMigrator] OK: {Step}", name);
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "[DbMigrator] ERROR en {Step}: {Message}", name, ex.Message);
                // Continúa con el siguiente paso — no aborta el arranque
            }
        }

        await SeedEmpresaConfigAsync(conn, logger);
        await SyncEnvVarsAsync(conn, logger);
    }

    // Sincroniza configuración completa de la empresa en BD
    private static async Task SeedEmpresaConfigAsync(System.Data.IDbConnection conn, ILogger? logger)
    {
        var clausulaRep =
            "*Conforme a los arts. 17 y 18 TRLGDCU (Ley 1/2007) y art. 54 Código de Comercio:\n" +
            "1. Presupuesto previo obligatorio. La aceptación de la reparación implica vinculación al mismo.\n" +
            "2. Si no se autoriza la reparación o se rechaza tras inicio, se adeudarán 15 € (IVA no incluido) " +
            "por diagnóstico y manipulación (art. 7.2 TRLGDCU).\n" +
            "3. Depósito máximo 30 días naturales desde el aviso de finalización. Pasado ese plazo, el terminal " +
            "se considerará abandonado (art. 616 Código Civil en relación con el art. 54 Código de Comercio), " +
            "pudiendo ser vendido o reciclado sin derecho a reclamación posterior.";

        var datos = new (string clave, string valor, string desc)[]
        {
            ("empresa_nombre",    "DOCTOR MOVIL",                                   "Nombre comercial"),
            ("empresa_cif",       "54801248E",                                       "CIF / NIF"),
            ("empresa_telefono",  "624568022",                                       "Teléfono de contacto"),
            ("empresa_direccion", "PLAZA CHICA 10",                                  "Dirección"),
            ("empresa_ciudad",    "SAN JAVIER",                                      "Ciudad"),
            ("empresa_cp",        "30730",                                            "Código postal"),
            ("empresa_email",     "doctormovil20@gmail.com",                         "Email de empresa"),
            ("empresa_web",       "https://doctormovilsj.com/",                      "Sitio web"),
            ("empresa_logo",      "logos/logo.jpeg",                                 "Logo (ruta relativa a wwwroot)"),
            ("factura_pie_texto", "Gracias por confiar en doctor movil Reparaciones 624568022", "Pie de factura"),
            ("iva_porcentaje",    "21",                                               "IVA por defecto (%)"),
            ("ticket_formato",    "a4",                                               "Formato de impresión"),
            ("ticket_mostrar_qr", "true",                                             "Mostrar QR en tickets"),
            ("ticket_clausula_reparacion", clausulaRep,                              "Cláusula de reparación"),
            ("ticket_clausula_recogida",   "",                                        "Condiciones de recogida"),
            ("empresa_url_publica",        "",                                        "URL backend para links WhatsApp"),
            ("empresa_url_portal",         "",                                        "URL frontend para QR portal cliente"),
            ("smtp_from_name",    "doctor movil",                                     "Nombre remitente email"),
            ("smtp_from_email",   "doctormovil20@gmail.com",                         "Email remitente"),
            ("smtp_host",         "smtp.gmail.com",                                   "Servidor SMTP"),
            ("smtp_puerto",       "587",                                               "Puerto SMTP"),
            ("smtp_ssl",          "true",                                              "Usar SSL/TLS"),
            ("wa_msg_entrada",    "¡Hola {nombre}! Hemos recibido tu {dispositivo} en DOCTOR MOVIL. Orden #{orden}. Te avisamos en cuanto esté listo. ¡Gracias!\n🔗 Estado en tiempo real: {link_portal}", "WA — entrada registrada"),
            ("wa_msg_listo",       "¡Hola {nombre}! Tu {dispositivo} ya está listo para recoger. Orden #{orden} · {precio}€. Pasa cuando quieras por DOCTOR MOVIL.\n🔗 Ver estado: {link_portal}", "WA — listo para recoger"),
            ("wa_msg_recordatorio","Hola {nombre}, te recordamos que tienes el {dispositivo} (Orden #{orden}) pendiente de recoger en DOCTOR MOVIL. Importe: {precio}€. ¿Cuándo puedes pasarte?\n🔗 Ver estado: {link_portal}", "WA — recordatorio"),
            ("whatsapp_activo",      "false",                 "Activar WhatsApp"),
            ("twilio_account_sid",   "",                     "Twilio Account SID"),
            ("twilio_whatsapp_from", "whatsapp:+14155238886","Número remitente WhatsApp (sandbox)"),
            ("twilio_content_sid",   "",                     "ContentSid plantilla WhatsApp"),
            ("recordatorio_activo",  "true",                 "Activar recordatorios"),
            ("recordatorio_dias", "3",                                                "Días para recordatorio"),
            ("caja_activa",       "true",                                             "Módulo caja/TPV activo"),
            ("garantia_meses_defecto","12",                                           "Meses garantía por defecto"),
        };

        // ON CONFLICT DO UPDATE para que también actualice valores vacíos ya insertados
        const string sql = @"
            INSERT INTO configuracion (clave, valor, descripcion)
            VALUES (@Clave, @Valor, @Desc)
            ON CONFLICT (clave) DO UPDATE
                SET valor       = EXCLUDED.valor,
                    descripcion = EXCLUDED.descripcion";

        foreach (var (clave, valor, desc) in datos)
        {
            try
            {
                await conn.ExecuteAsync(sql, new { Clave = clave, Valor = valor, Desc = desc });
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "[DbMigrator] Error seed config {Clave}", clave);
            }
        }

        logger?.LogInformation("[DbMigrator] Seed configuracion DOCTOR MOVIL OK");
    }

    // Sobreescribe claves de configuracion con variables de entorno de Railway/Docker
    private static async Task SyncEnvVarsAsync(System.Data.IDbConnection conn, ILogger? logger)
    {
        var vars = new Dictionary<string, string?>
        {
            // SMTP
            ["smtp_host"]       = Environment.GetEnvironmentVariable("SMTP_HOST"),
            ["smtp_puerto"]     = Environment.GetEnvironmentVariable("SMTP_PUERTO"),
            ["smtp_ssl"]        = Environment.GetEnvironmentVariable("SMTP_SSL"),
            ["smtp_usuario"]    = Environment.GetEnvironmentVariable("SMTP_USUARIO"),
            ["smtp_password"]   = Environment.GetEnvironmentVariable("SMTP_PASSWORD"),
            ["smtp_from_name"]  = Environment.GetEnvironmentVariable("SMTP_FROM_NAME"),
            ["smtp_from_email"] = Environment.GetEnvironmentVariable("SMTP_FROM_EMAIL"),
            // Empresa (Railway Variables)
            ["empresa_nombre"]    = Environment.GetEnvironmentVariable("EMPRESA_NOMBRE"),
            ["empresa_cif"]       = Environment.GetEnvironmentVariable("EMPRESA_CIF"),
            ["empresa_telefono"]  = Environment.GetEnvironmentVariable("EMPRESA_TELEFONO"),
            ["empresa_direccion"] = Environment.GetEnvironmentVariable("EMPRESA_DIRECCION"),
            ["empresa_ciudad"]      = Environment.GetEnvironmentVariable("EMPRESA_CIUDAD"),
            ["empresa_cp"]          = Environment.GetEnvironmentVariable("EMPRESA_CP"),
            ["empresa_email"]       = Environment.GetEnvironmentVariable("EMPRESA_EMAIL"),
            ["empresa_url_publica"]  = Environment.GetEnvironmentVariable("EMPRESA_URL_PUBLICA"),
            ["empresa_url_portal"]   = Environment.GetEnvironmentVariable("EMPRESA_URL_PORTAL"),
            // Twilio — todas las credenciales solo via variable de entorno o UI Empresa
            ["twilio_account_sid"]  = Environment.GetEnvironmentVariable("TWILIO_ACCOUNT_SID"),
            ["twilio_auth_token"]   = Environment.GetEnvironmentVariable("TWILIO_AUTH_TOKEN"),
            ["twilio_whatsapp_from"]= Environment.GetEnvironmentVariable("TWILIO_WHATSAPP_FROM"),
            ["twilio_content_sid"]  = Environment.GetEnvironmentVariable("TWILIO_CONTENT_SID"),
        };

        const string sql = "UPDATE configuracion SET valor = @Valor WHERE clave = @Clave";

        foreach (var (clave, valor) in vars)
        {
            if (string.IsNullOrEmpty(valor)) continue;
            try
            {
                await conn.ExecuteAsync(sql, new { Clave = clave, Valor = valor });
            }
            catch (Exception ex)
            {
                logger?.LogError(ex, "[DbMigrator] Error sync env var {Clave}", clave);
            }
        }
    }
}
