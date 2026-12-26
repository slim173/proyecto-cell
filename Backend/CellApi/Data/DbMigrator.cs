using Dapper;
using Microsoft.Extensions.Logging;
using System.Data;

namespace CellApi.Data;

public static class DbMigrator
{
    // ════════════════════════════════════════════════════════════════
    // Punto de entrada principal (arranque del backend)
    // ════════════════════════════════════════════════════════════════
    public static async Task RunAsync(DbConnectionFactory db, ILogger? logger = null)
    {
        using var conn = db.CreateMasterConnection();

        // 1. Tablas maestras en public (empresas_tenant, columnas en usuarios)
        await RunMasterMigrationsAsync(conn, logger);

        // 2. Tablas de negocio en public (empresa raíz — Doctor Móvil)
        await RunTenantTablesAsync(conn, logger);

        // 3. Seed y sincronización para la empresa raíz
        await SeedEmpresaConfigAsync(conn, logger);
        await SyncEnvVarsAsync(conn, logger);

        // 4. Las mismas migraciones en el schema de cada una de las demás empresas
        var schemas = await conn.QueryAsync<string>(
            "SELECT schema_name FROM public.empresas_tenant WHERE schema_name <> 'public'");
        foreach (var schema in schemas)
        {
            try
            {
                using var connTenant = db.CreateConnectionForSchema(schema);
                await RunTenantTablesAsync(connTenant, logger);
            }
            catch (Exception ex) { logger?.LogError(ex, "[Tenant] No se pudo migrar el schema {Schema}", schema); }
        }

        await CrearAdminInicialAsync(conn, logger);
    }

    /// <summary>
    /// En una instalación nueva (sin usuarios) crea el usuario "admin". La contraseña sale de la variable
    /// ADMIN_PASSWORD o se genera al azar: nunca hay una contraseña común a todas las instalaciones.
    /// </summary>
    private static async Task CrearAdminInicialAsync(IDbConnection conn, ILogger? logger)
    {
        if (await conn.ExecuteScalarAsync<bool>("SELECT EXISTS (SELECT 1 FROM public.usuarios)")) return;

        var configurada = Environment.GetEnvironmentVariable("ADMIN_PASSWORD");
        var password    = string.IsNullOrWhiteSpace(configurada)
            ? Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(6)).ToLowerInvariant()
            : configurada;

        await conn.ExecuteAsync(@"
            INSERT INTO public.usuarios (nombre, username, password_hash, rol, activo, empresa_id, schema_name)
            VALUES ('Administrador', 'admin', @Hash, 'admin', true,
                    (SELECT id FROM public.empresas_tenant WHERE schema_name = 'public'), 'public')",
            new { Hash = BCrypt.Net.BCrypt.HashPassword(password, 12) });

        if (!string.IsNullOrWhiteSpace(configurada)) return;

        if (OperatingSystem.IsWindows())
        {
            // Como servicio de Windows no hay consola visible: se deja en un archivo junto al ejecutable
            var ruta = Path.Combine(AppContext.BaseDirectory, "CREDENCIALES-INICIALES.txt");
            await File.WriteAllTextAsync(ruta,
                $"Usuario: admin\r\nContraseña: {password}\r\n\r\nCámbiala en Perfil y borra este archivo.\r\n");
            logger?.LogWarning("Usuario inicial creado. Credenciales en {Ruta}", ruta);
        }
        else
            logger?.LogWarning("Usuario inicial creado: admin / {Password} — cámbiala en cuanto entres", password);
    }

    // ════════════════════════════════════════════════════════════════
    // Tablas maestras (solo en public, una vez al arrancar)
    // ════════════════════════════════════════════════════════════════
    private static async Task RunMasterMigrationsAsync(IDbConnection conn, ILogger? logger)
    {
        var steps = new (string name, string sql)[]
        {
            ("empresas_tenant_table", @"
                CREATE TABLE IF NOT EXISTS public.empresas_tenant (
                    id             INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre         VARCHAR(200) NOT NULL,
                    schema_name    VARCHAR(63)  NOT NULL,
                    email_contacto VARCHAR(200),
                    activa         BOOLEAN      NOT NULL DEFAULT true,
                    fecha_creacion TIMESTAMP    NOT NULL DEFAULT NOW(),
                    CONSTRAINT uq_empresas_tenant_schema UNIQUE (schema_name)
                )"),

            ("usuarios_table", @"
                CREATE TABLE IF NOT EXISTS public.usuarios (
                    id             INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre         VARCHAR(100) NOT NULL,
                    username       VARCHAR(50)  NOT NULL UNIQUE,
                    password_hash  VARCHAR(255) NOT NULL,
                    activo         BOOLEAN      NOT NULL DEFAULT true,
                    fecha_creacion TIMESTAMPTZ  NOT NULL DEFAULT NOW()
                )"),

            ("col_usuarios_email", "ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS email VARCHAR(150)"),

            ("col_usuarios_rol",
                "ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS rol VARCHAR(20) NOT NULL DEFAULT 'empleado'"),

            ("col_usuarios_idioma",
                "ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS idioma VARCHAR(5)"),

            // Técnicos que salen en la página pública
            ("col_usuarios_web", @"
                ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS especialidad   VARCHAR(100);
                ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS mostrar_en_web BOOLEAN NOT NULL DEFAULT false"),

            ("col_usuarios_empresa_id",
                "ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS empresa_id  INTEGER"),

            ("col_usuarios_schema_name",
                "ALTER TABLE public.usuarios ADD COLUMN IF NOT EXISTS schema_name VARCHAR(63) DEFAULT 'public'"),

            // Tipo de negocio: "taller" (reparación de móviles) o "cafeteria" (TPV de mostrador)
            ("col_empresas_tipo",
                "ALTER TABLE public.empresas_tenant ADD COLUMN IF NOT EXISTS tipo VARCHAR(20) NOT NULL DEFAULT 'taller'"),

            ("seed_empresa_raiz", @"
                INSERT INTO public.empresas_tenant (nombre, schema_name, activa, fecha_creacion)
                VALUES ('Doctor Móvil', 'public', true, NOW())
                ON CONFLICT (schema_name) DO NOTHING"),

            ("seed_usuarios_empresa_raiz", @"
                UPDATE public.usuarios
                SET empresa_id  = (SELECT id FROM public.empresas_tenant WHERE schema_name = 'public' LIMIT 1),
                    schema_name = 'public'
                WHERE empresa_id IS NULL AND COALESCE(schema_name, 'public') = 'public'"),
        };

        foreach (var (name, sql) in steps)
        {
            try { await conn.ExecuteAsync(sql); logger?.LogInformation("[Master] OK: {Step}", name); }
            catch (Exception ex) { logger?.LogError(ex, "[Master] ERROR {Step}: {Msg}", name, ex.Message); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    // Tablas de negocio — se ejecuta en CUALQUIER schema de tenant.
    // La conexión debe tener ya el search_path correcto.
    // ════════════════════════════════════════════════════════════════
    public static async Task RunTenantTablesAsync(IDbConnection conn, ILogger? logger, bool abortarSiFalla = false)
    {
        var steps = new (string name, string sql)[]
        {
            // ── Tablas base (sin dependencias) ───────────────────
            ("categorias", @"
                CREATE TABLE IF NOT EXISTS categorias (
                    id             INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre         VARCHAR(100) NOT NULL,
                    descripcion    TEXT,
                    activo         BOOLEAN      NOT NULL DEFAULT true,
                    fecha_creacion TIMESTAMP    NOT NULL DEFAULT NOW()
                )"),

            ("clientes", @"
                CREATE TABLE IF NOT EXISTS clientes (
                    id                 INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre             VARCHAR(150) NOT NULL,
                    apellidos          VARCHAR(150),
                    email              VARCHAR(200),
                    telefono           VARCHAR(20),
                    direccion          TEXT,
                    ciudad             VARCHAR(100),
                    codigo_postal      VARCHAR(10),
                    nif                VARCHAR(20),
                    activo             BOOLEAN      NOT NULL DEFAULT true,
                    observaciones      TEXT,
                    fecha_creacion     TIMESTAMP    NOT NULL DEFAULT NOW(),
                    fecha_modificacion TIMESTAMP
                )"),

            ("clientes_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_clientes_nombre ON clientes (nombre, apellidos);
                CREATE INDEX IF NOT EXISTS idx_clientes_activo ON clientes (activo)"),

            ("proveedores", @"
                CREATE TABLE IF NOT EXISTS proveedores (
                    id                 INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre             VARCHAR(150) NOT NULL,
                    email              VARCHAR(200),
                    telefono           VARCHAR(20),
                    direccion          TEXT,
                    ciudad             VARCHAR(100),
                    codigo_postal      VARCHAR(10),
                    cif                VARCHAR(20),
                    activo             BOOLEAN      NOT NULL DEFAULT true,
                    observaciones      TEXT,
                    fecha_creacion     TIMESTAMP    NOT NULL DEFAULT NOW(),
                    fecha_modificacion TIMESTAMP
                )"),

            ("numeracion_secuencias", @"
                CREATE TABLE IF NOT EXISTS numeracion_secuencias (
                    id     INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    tipo   VARCHAR(20) NOT NULL,
                    anio   INTEGER     NOT NULL,
                    ultimo INTEGER     NOT NULL DEFAULT 0,
                    CONSTRAINT uq_numeracion_tipo_anio UNIQUE (tipo, anio)
                )"),

            ("fn_get_next_numero", @"
                CREATE OR REPLACE FUNCTION get_next_numero(p_tipo VARCHAR, p_anio INTEGER)
                RETURNS INTEGER AS $$
                DECLARE v_ultimo INTEGER;
                BEGIN
                    INSERT INTO numeracion_secuencias (tipo, anio, ultimo) VALUES (p_tipo, p_anio, 1)
                    ON CONFLICT (tipo, anio) DO UPDATE SET ultimo = numeracion_secuencias.ultimo + 1
                    RETURNING ultimo INTO v_ultimo;
                    RETURN v_ultimo;
                END;
                $$ LANGUAGE plpgsql"),

            // ── Productos ────────────────────────────────────────
            ("productos", @"
                CREATE TABLE IF NOT EXISTS productos (
                    id                 INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    codigo             VARCHAR(50),
                    nombre             VARCHAR(200)  NOT NULL,
                    descripcion        TEXT,
                    categoria_id       INTEGER       REFERENCES categorias(id) ON DELETE SET NULL,
                    precio_venta       NUMERIC(10,2) NOT NULL DEFAULT 0,
                    costo              NUMERIC(10,2) NOT NULL DEFAULT 0,
                    stock              INTEGER       NOT NULL DEFAULT 0,
                    stock_minimo       INTEGER       NOT NULL DEFAULT 0,
                    unidad_medida      VARCHAR(30)   DEFAULT 'unidad',
                    activo             BOOLEAN       NOT NULL DEFAULT true,
                    fecha_creacion     TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_modificacion TIMESTAMP,
                    CONSTRAINT uq_productos_codigo UNIQUE (codigo)
                )"),

            ("productos_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_productos_nombre     ON productos (nombre);
                CREATE INDEX IF NOT EXISTS idx_productos_activo     ON productos (activo);
                CREATE INDEX IF NOT EXISTS idx_productos_stock_bajo ON productos (stock, stock_minimo) WHERE activo = true"),

            // ── Ventas ───────────────────────────────────────────
            ("ventas", @"
                CREATE TABLE IF NOT EXISTS ventas (
                    id                 INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_venta       VARCHAR(20)   NOT NULL,
                    cliente_id         INTEGER       NOT NULL REFERENCES clientes(id),
                    fecha              TIMESTAMP     NOT NULL DEFAULT NOW(),
                    base_imponible     NUMERIC(10,2) NOT NULL DEFAULT 0,
                    porcentaje_iva     NUMERIC(5,2)  NOT NULL DEFAULT 21.00,
                    importe_iva        NUMERIC(10,2) NOT NULL DEFAULT 0,
                    total              NUMERIC(10,2) NOT NULL DEFAULT 0,
                    estado             VARCHAR(20)   NOT NULL DEFAULT 'pendiente',
                    metodo_pago        VARCHAR(50)   DEFAULT 'efectivo',
                    observaciones      TEXT,
                    factura_enviada    BOOLEAN       NOT NULL DEFAULT false,
                    fecha_creacion     TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_modificacion TIMESTAMP,
                    CONSTRAINT uq_ventas_numero   UNIQUE (numero_venta),
                    CONSTRAINT chk_ventas_estado  CHECK (estado IN ('pendiente','cobrada','anulada'))
                )"),

            ("venta_detalles", @"
                CREATE TABLE IF NOT EXISTS venta_detalles (
                    id              INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    venta_id        INTEGER       NOT NULL REFERENCES ventas(id) ON DELETE CASCADE,
                    producto_id     INTEGER       REFERENCES productos(id) ON DELETE SET NULL,
                    descripcion     VARCHAR(300)  NOT NULL,
                    cantidad        INTEGER       NOT NULL DEFAULT 1,
                    precio_unitario NUMERIC(10,2) NOT NULL DEFAULT 0,
                    subtotal        NUMERIC(10,2) NOT NULL DEFAULT 0
                )"),

            ("fn_numero_venta", @"
                CREATE OR REPLACE FUNCTION generar_numero_venta()
                RETURNS VARCHAR AS $$
                DECLARE v_anio INTEGER := EXTRACT(YEAR FROM NOW())::INTEGER; v_seq INTEGER;
                BEGIN v_seq := get_next_numero('venta', v_anio);
                    RETURN 'V-' || v_anio::TEXT || LPAD(v_seq::TEXT, 4, '0'); END;
                $$ LANGUAGE plpgsql"),

            // ── Reparaciones ─────────────────────────────────────
            ("reparaciones", @"
                CREATE TABLE IF NOT EXISTS reparaciones (
                    id                     INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_orden           VARCHAR(20)   NOT NULL,
                    cliente_id             INTEGER       NOT NULL REFERENCES clientes(id),
                    dispositivo            VARCHAR(200)  NOT NULL,
                    marca                  VARCHAR(100),
                    modelo                 VARCHAR(100),
                    imei                   VARCHAR(20),
                    codigo_desbloqueo      VARCHAR(50),
                    patron_desbloqueo      VARCHAR(9),
                    estado_entrada_json    JSONB,
                    descripcion_falla      TEXT          NOT NULL,
                    observaciones_tecnico  TEXT,
                    solucion               TEXT,
                    estado                 VARCHAR(30)   NOT NULL DEFAULT 'recibido',
                    prioridad              VARCHAR(20)   NOT NULL DEFAULT 'normal',
                    precio_estimado        NUMERIC(10,2),
                    precio_final           NUMERIC(10,2),
                    base_imponible         NUMERIC(10,2),
                    porcentaje_iva         NUMERIC(5,2)  DEFAULT 21.00,
                    importe_iva            NUMERIC(10,2),
                    total                  NUMERIC(10,2),
                    tecnico_asignado       VARCHAR(150),
                    fecha_recepcion        TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_estimada_entrega DATE,
                    fecha_entrega_real     TIMESTAMP,
                    factura_enviada        BOOLEAN       NOT NULL DEFAULT false,
                    recordatorio_enviado   BOOLEAN       NOT NULL DEFAULT false,
                    fecha_creacion         TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_modificacion     TIMESTAMP,
                    CONSTRAINT uq_reparaciones_numero UNIQUE (numero_orden),
                    CONSTRAINT chk_rep_estado    CHECK (estado IN ('recibido','diagnosticado','en_reparacion','reparado','entregado','no_reparable')),
                    CONSTRAINT chk_rep_prioridad CHECK (prioridad IN ('baja','normal','alta','urgente'))
                )"),

            ("reparaciones_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_reparaciones_cliente ON reparaciones (cliente_id);
                CREATE INDEX IF NOT EXISTS idx_reparaciones_estado  ON reparaciones (estado);
                CREATE INDEX IF NOT EXISTS idx_reparaciones_fecha   ON reparaciones (fecha_recepcion DESC)"),

            ("reparacion_detalles", @"
                CREATE TABLE IF NOT EXISTS reparacion_detalles (
                    id              INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    reparacion_id   INTEGER       NOT NULL REFERENCES reparaciones(id) ON DELETE CASCADE,
                    producto_id     INTEGER       REFERENCES productos(id) ON DELETE SET NULL,
                    descripcion     VARCHAR(300)  NOT NULL,
                    cantidad        INTEGER       NOT NULL DEFAULT 1,
                    precio_unitario NUMERIC(10,2) NOT NULL DEFAULT 0,
                    subtotal        NUMERIC(10,2) NOT NULL DEFAULT 0
                )"),

            ("fn_numero_reparacion", @"
                CREATE OR REPLACE FUNCTION generar_numero_reparacion()
                RETURNS VARCHAR AS $$
                DECLARE v_anio INTEGER := EXTRACT(YEAR FROM NOW())::INTEGER; v_seq INTEGER;
                BEGIN v_seq := get_next_numero('reparacion', v_anio);
                    RETURN 'R-' || v_anio::TEXT || LPAD(v_seq::TEXT, 4, '0'); END;
                $$ LANGUAGE plpgsql"),

            // ── Facturas ─────────────────────────────────────────
            ("facturas", @"
                CREATE TABLE IF NOT EXISTS facturas (
                    id               INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_factura   VARCHAR(20)   NOT NULL,
                    venta_id         INTEGER       REFERENCES ventas(id) ON DELETE RESTRICT,
                    reparacion_id    INTEGER       REFERENCES reparaciones(id) ON DELETE RESTRICT,
                    cliente_id       INTEGER       NOT NULL REFERENCES clientes(id),
                    cliente_nombre   VARCHAR(200),
                    cliente_apellidos VARCHAR(200),
                    cliente_nif      VARCHAR(20),
                    cliente_direccion TEXT,
                    fecha_emision    DATE          NOT NULL DEFAULT CURRENT_DATE,
                    base_imponible   NUMERIC(10,2) NOT NULL DEFAULT 0,
                    porcentaje_iva   NUMERIC(5,2)  NOT NULL DEFAULT 21.00,
                    importe_iva      NUMERIC(10,2) NOT NULL DEFAULT 0,
                    total            NUMERIC(10,2) NOT NULL DEFAULT 0,
                    pdf_path         VARCHAR(500),
                    anulada          BOOLEAN       NOT NULL DEFAULT false,
                    motivo_anulacion TEXT,
                    fecha_creacion   TIMESTAMP     NOT NULL DEFAULT NOW(),
                    CONSTRAINT uq_facturas_numero UNIQUE (numero_factura),
                    CONSTRAINT chk_facturas_origen CHECK (venta_id IS NULL OR reparacion_id IS NULL)
                )"),

            ("facturas_indexes", @"
                CREATE INDEX IF NOT EXISTS idx_facturas_cliente    ON facturas (cliente_id);
                CREATE INDEX IF NOT EXISTS idx_facturas_reparacion ON facturas (reparacion_id);
                CREATE INDEX IF NOT EXISTS idx_facturas_fecha      ON facturas (fecha_emision DESC)"),

            ("fn_numero_factura", @"
                CREATE OR REPLACE FUNCTION generar_numero_factura()
                RETURNS VARCHAR AS $$
                DECLARE v_anio INTEGER := EXTRACT(YEAR FROM NOW())::INTEGER; v_seq INTEGER;
                BEGIN v_seq := get_next_numero('factura', v_anio);
                    RETURN 'F-' || v_anio::TEXT || '-' || LPAD(v_seq::TEXT, 4, '0'); END;
                $$ LANGUAGE plpgsql"),

            // ── Compras ──────────────────────────────────────────
            ("compras", @"
                CREATE TABLE IF NOT EXISTS compras (
                    id                 INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    numero_compra      VARCHAR(20)   NOT NULL,
                    proveedor_id       INTEGER       NOT NULL REFERENCES proveedores(id),
                    fecha              TIMESTAMP     NOT NULL DEFAULT NOW(),
                    total              NUMERIC(10,2) NOT NULL DEFAULT 0,
                    estado             VARCHAR(20)   NOT NULL DEFAULT 'pendiente',
                    observaciones      TEXT,
                    fecha_creacion     TIMESTAMP     NOT NULL DEFAULT NOW(),
                    fecha_modificacion TIMESTAMP,
                    CONSTRAINT uq_compras_numero UNIQUE (numero_compra),
                    CONSTRAINT chk_compras_estado CHECK (estado IN ('pendiente','recibida','anulada'))
                )"),

            ("compra_detalles", @"
                CREATE TABLE IF NOT EXISTS compra_detalles (
                    id              INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    compra_id       INTEGER       NOT NULL REFERENCES compras(id) ON DELETE CASCADE,
                    producto_id     INTEGER       NOT NULL REFERENCES productos(id),
                    cantidad        INTEGER       NOT NULL DEFAULT 1,
                    costo_unitario  NUMERIC(10,2) NOT NULL DEFAULT 0,
                    subtotal        NUMERIC(10,2) NOT NULL DEFAULT 0
                )"),

            ("fn_numero_compra", @"
                CREATE OR REPLACE FUNCTION generar_numero_compra()
                RETURNS VARCHAR AS $$
                DECLARE v_anio INTEGER := EXTRACT(YEAR FROM NOW())::INTEGER; v_seq INTEGER;
                BEGIN v_seq := get_next_numero('compra', v_anio);
                    RETURN 'C-' || v_anio::TEXT || LPAD(v_seq::TEXT, 4, '0'); END;
                $$ LANGUAGE plpgsql"),

            // ── Inventario ───────────────────────────────────────
            ("inventario_movimientos", @"
                CREATE TABLE IF NOT EXISTS inventario_movimientos (
                    id              INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    producto_id     INTEGER      NOT NULL REFERENCES productos(id),
                    tipo            VARCHAR(20)  NOT NULL,
                    cantidad        INTEGER      NOT NULL,
                    stock_anterior  INTEGER      NOT NULL,
                    stock_posterior INTEGER      NOT NULL,
                    referencia_tipo VARCHAR(20),
                    referencia_id   INTEGER,
                    observaciones   TEXT,
                    usuario         VARCHAR(100) DEFAULT 'sistema',
                    fecha           TIMESTAMP    NOT NULL DEFAULT NOW(),
                    CONSTRAINT chk_inv_tipo CHECK (tipo IN ('entrada','salida','ajuste'))
                )"),

            // ── Email logs ───────────────────────────────────────
            ("email_logs", @"
                CREATE TABLE IF NOT EXISTS email_logs (
                    id              INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    destinatario    VARCHAR(200) NOT NULL,
                    asunto          VARCHAR(300) NOT NULL,
                    cuerpo          TEXT,
                    tipo            VARCHAR(50),
                    referencia_tipo VARCHAR(30),
                    referencia_id   INTEGER,
                    estado          VARCHAR(20)  NOT NULL DEFAULT 'pendiente',
                    error_mensaje   TEXT,
                    intentos        INTEGER      NOT NULL DEFAULT 0,
                    fecha_envio     TIMESTAMP,
                    fecha_creacion  TIMESTAMP    NOT NULL DEFAULT NOW(),
                    CONSTRAINT chk_email_estado CHECK (estado IN ('pendiente','enviado','error'))
                )"),

            // ── Configuracion ─────────────────────────────────────
            ("configuracion_table", @"
                CREATE TABLE IF NOT EXISTS configuracion (
                    id          INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    clave       VARCHAR(100) NOT NULL,
                    valor       TEXT,
                    descripcion VARCHAR(300),
                    CONSTRAINT uq_configuracion_clave UNIQUE (clave)
                )"),

            // ── Garantías ─────────────────────────────────────────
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

            // ── Caja / TPV ────────────────────────────────────────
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

            ("fn_numero_sesion_caja", @"
                CREATE OR REPLACE FUNCTION generar_numero_sesion_caja()
                RETURNS VARCHAR AS $$
                DECLARE v_anio INTEGER := EXTRACT(YEAR FROM NOW())::INTEGER; v_seq INTEGER;
                BEGIN v_seq := get_next_numero('caja_sesion', v_anio);
                    RETURN 'S-' || v_anio::TEXT || LPAD(v_seq::TEXT, 4, '0'); END;
                $$ LANGUAGE plpgsql"),

            // ── Imágenes reparación ───────────────────────────────
            ("reparacion_imagenes_table", @"
                CREATE TABLE IF NOT EXISTS reparacion_imagenes (
                    id             INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    reparacion_id  INTEGER      NOT NULL REFERENCES reparaciones(id) ON DELETE CASCADE,
                    ruta_imagen    VARCHAR(500) NOT NULL,
                    nombre_archivo VARCHAR(300),
                    fecha          TIMESTAMP    NOT NULL DEFAULT NOW()
                )"),

            // ── Citas ─────────────────────────────────────────────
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

            // ── Actualización de bases de datos anteriores ────────
            ("ventas_descuento", @"
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS descuento      NUMERIC(10,2) NOT NULL DEFAULT 0;
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS tipo_descuento VARCHAR(20)   NOT NULL DEFAULT 'importe'"),

            ("reparaciones_columnas", @"
                ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS solucion             TEXT;
                ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS recordatorio_enviado BOOLEAN NOT NULL DEFAULT false"),

            // Contraseña/PIN de pantalla y patrón de desbloqueo del equipo
            ("reparaciones_desbloqueo", @"
                ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS codigo_desbloqueo VARCHAR(50);
                ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS patron_desbloqueo VARCHAR(9)"),

            // Checklist de entrada, daños previos y accesorios entregados (JSON)
            ("reparaciones_estado_entrada", @"
                ALTER TABLE reparaciones ADD COLUMN IF NOT EXISTS estado_entrada_json JSONB"),

            ("facturas_origen_manual", @"
                ALTER TABLE facturas DROP CONSTRAINT IF EXISTS chk_facturas_origen;
                ALTER TABLE facturas ADD  CONSTRAINT chk_facturas_origen CHECK (venta_id IS NULL OR reparacion_id IS NULL)"),

            // Copia de los datos fiscales del cliente: la factura no cambia si luego se edita el cliente
            ("facturas_datos_cliente", @"
                ALTER TABLE facturas ADD COLUMN IF NOT EXISTS cliente_nombre    VARCHAR(200);
                ALTER TABLE facturas ADD COLUMN IF NOT EXISTS cliente_apellidos VARCHAR(200);
                ALTER TABLE facturas ADD COLUMN IF NOT EXISTS cliente_nif       VARCHAR(20);
                ALTER TABLE facturas ADD COLUMN IF NOT EXISTS cliente_direccion TEXT;
                UPDATE facturas f SET cliente_nombre    = c.nombre,
                                      cliente_apellidos = c.apellidos,
                                      cliente_nif       = c.nif,
                                      cliente_direccion = c.direccion
                FROM clientes c WHERE c.id = f.cliente_id AND f.cliente_nombre IS NULL"),

            ("factura_lineas", @"
                CREATE TABLE IF NOT EXISTS factura_lineas (
                    id              INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    factura_id      INTEGER       NOT NULL REFERENCES facturas(id) ON DELETE CASCADE,
                    descripcion     TEXT          NOT NULL,
                    cantidad        INTEGER       NOT NULL DEFAULT 1,
                    precio_unitario NUMERIC(10,2) NOT NULL DEFAULT 0,
                    subtotal        NUMERIC(10,2) NOT NULL DEFAULT 0
                );
                CREATE INDEX IF NOT EXISTS idx_factura_lineas_factura ON factura_lineas (factura_id)"),

            // Como máximo una factura vigente por venta o reparación
            ("facturas_una_vigente", @"
                CREATE UNIQUE INDEX IF NOT EXISTS uq_factura_vigente_venta
                    ON facturas (venta_id) WHERE NOT anulada;
                CREATE UNIQUE INDEX IF NOT EXISTS uq_factura_vigente_reparacion
                    ON facturas (reparacion_id) WHERE NOT anulada"),

            ("facturas_observaciones", @"
                ALTER TABLE facturas ADD COLUMN IF NOT EXISTS observaciones TEXT"),

            // ── VeriFactu: registros de facturación encadenados ──
            ("verifactu_registros", @"
                CREATE TABLE IF NOT EXISTS verifactu_registros (
                    id                    INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    factura_id            INTEGER       NOT NULL REFERENCES facturas(id),
                    tipo                  VARCHAR(10)   NOT NULL,
                    nif_emisor            VARCHAR(20)   NOT NULL,
                    nombre_emisor         VARCHAR(120)  NOT NULL,
                    num_serie_factura     VARCHAR(60)   NOT NULL,
                    fecha_expedicion      DATE          NOT NULL,
                    tipo_factura          VARCHAR(2),
                    descripcion_operacion VARCHAR(500),
                    destinatario_nombre   VARCHAR(120),
                    destinatario_nif      VARCHAR(20),
                    porcentaje_iva        NUMERIC(5,2),
                    base_imponible        NUMERIC(12,2),
                    cuota_total           NUMERIC(12,2),
                    importe_total         NUMERIC(12,2),
                    registro_anterior_id  INTEGER       REFERENCES verifactu_registros(id),
                    huella_anterior       VARCHAR(64),
                    fecha_hora_huso_gen   VARCHAR(30)   NOT NULL,
                    huella                VARCHAR(64)   NOT NULL,
                    numero_instalacion    VARCHAR(100)  NOT NULL,
                    estado                VARCHAR(20)   NOT NULL DEFAULT 'pendiente',
                    csv                   VARCHAR(40),
                    codigo_error          VARCHAR(10),
                    descripcion_error     TEXT,
                    intentos              INTEGER       NOT NULL DEFAULT 0,
                    fecha_envio           TIMESTAMP,
                    fecha_creacion        TIMESTAMP     NOT NULL DEFAULT NOW(),
                    CONSTRAINT chk_verifactu_tipo   CHECK (tipo IN ('alta','anulacion')),
                    CONSTRAINT chk_verifactu_estado CHECK (estado IN ('pendiente','correcto','aceptado_errores','incorrecto'))
                );
                CREATE INDEX IF NOT EXISTS idx_verifactu_factura   ON verifactu_registros (factura_id);
                CREATE INDEX IF NOT EXISTS idx_verifactu_pendiente ON verifactu_registros (id) WHERE estado = 'pendiente'"),

            // Los registros no se pueden borrar ni alterar: solo cambian los datos del envío
            ("verifactu_inmutable", @"
                CREATE OR REPLACE FUNCTION verifactu_inmutable() RETURNS trigger AS $$
                BEGIN
                    IF TG_OP = 'DELETE' THEN
                        RAISE EXCEPTION 'Los registros VeriFactu no se pueden borrar';
                    END IF;
                    IF (NEW.factura_id, NEW.tipo, NEW.nif_emisor, NEW.num_serie_factura, NEW.fecha_expedicion,
                        NEW.tipo_factura, NEW.cuota_total, NEW.importe_total, NEW.huella_anterior,
                        NEW.fecha_hora_huso_gen, NEW.huella)
                       IS DISTINCT FROM
                       (OLD.factura_id, OLD.tipo, OLD.nif_emisor, OLD.num_serie_factura, OLD.fecha_expedicion,
                        OLD.tipo_factura, OLD.cuota_total, OLD.importe_total, OLD.huella_anterior,
                        OLD.fecha_hora_huso_gen, OLD.huella) THEN
                        RAISE EXCEPTION 'Los registros VeriFactu no se pueden modificar';
                    END IF;
                    RETURN NEW;
                END; $$ LANGUAGE plpgsql;
                DROP TRIGGER IF EXISTS trg_verifactu_inmutable ON verifactu_registros;
                CREATE TRIGGER trg_verifactu_inmutable BEFORE UPDATE OR DELETE ON verifactu_registros
                    FOR EACH ROW EXECUTE FUNCTION verifactu_inmutable()"),

            // ── Página pública ────────────────────────────────────
            // Fotos de reparaciones que la tienda decide enseñar (antes / después)
            ("reparacion_imagenes_web", @"
                ALTER TABLE reparacion_imagenes ADD COLUMN IF NOT EXISTS publica  BOOLEAN NOT NULL DEFAULT false;
                ALTER TABLE reparacion_imagenes ADD COLUMN IF NOT EXISTS etiqueta VARCHAR(10);
                CREATE INDEX IF NOT EXISTS idx_reparacion_imagenes_publicas ON reparacion_imagenes (reparacion_id) WHERE publica"),

            // Citas pedidas desde la web
            ("citas_origen", @"
                ALTER TABLE citas ADD COLUMN IF NOT EXISTS origen VARCHAR(10) NOT NULL DEFAULT 'tienda';
                CREATE INDEX IF NOT EXISTS idx_citas_fecha_hora ON citas (fecha_hora)"),

            // Mensajes del formulario de contacto
            ("mensajes_web", @"
                CREATE TABLE IF NOT EXISTS mensajes_web (
                    id        INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre    VARCHAR(100) NOT NULL,
                    telefono  VARCHAR(20),
                    email     VARCHAR(150),
                    asunto    VARCHAR(20)  NOT NULL DEFAULT 'consulta',
                    mensaje   TEXT         NOT NULL,
                    leido     BOOLEAN      NOT NULL DEFAULT false,
                    fecha     TIMESTAMP    NOT NULL DEFAULT NOW()
                );
                CREATE INDEX IF NOT EXISTS idx_mensajes_web_pendientes ON mensajes_web (fecha) WHERE NOT leido"),

            // Imágenes de la página web (portada y ofertas). En la base de datos y no en disco:
            // en Railway los archivos subidos se pierden en cada despliegue.
            ("web_imagenes", @"
                CREATE TABLE IF NOT EXISTS web_imagenes (
                    id        INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    tipo      VARCHAR(30) NOT NULL,
                    contenido BYTEA       NOT NULL,
                    fecha     TIMESTAMP   NOT NULL DEFAULT NOW()
                )"),

            // ── Cafetería (TPV de mostrador) ──────────────────────
            // Productos sin control de stock (un café no tiene existencias) y orden en la carta
            ("cafe_columnas", @"
                ALTER TABLE productos  ADD COLUMN IF NOT EXISTS controla_stock BOOLEAN    NOT NULL DEFAULT true;
                ALTER TABLE productos  ADD COLUMN IF NOT EXISTS orden          INTEGER    NOT NULL DEFAULT 0;
                ALTER TABLE categorias ADD COLUMN IF NOT EXISTS color          VARCHAR(7);
                ALTER TABLE categorias ADD COLUMN IF NOT EXISTS orden          INTEGER    NOT NULL DEFAULT 0;
                ALTER TABLE ventas     ADD COLUMN IF NOT EXISTS usuario        VARCHAR(150);
                ALTER TABLE venta_detalles ADD COLUMN IF NOT EXISTS importe_con_iva NUMERIC(10,2)"),

            // Registro de jornada: entrada y salida de cada empleado. Si el encargado corrige
            // un fichaje queda anotado quién y cuándo.
            ("fichajes", @"
                CREATE TABLE IF NOT EXISTS fichajes (
                    id                 INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    usuario            VARCHAR(50)  NOT NULL,
                    nombre             VARCHAR(100) NOT NULL,
                    entrada            TIMESTAMP    NOT NULL,
                    salida             TIMESTAMP,
                    nota               VARCHAR(300),
                    modificado_por     VARCHAR(50),
                    fecha_modificacion TIMESTAMP,
                    CONSTRAINT chk_fichajes_salida CHECK (salida IS NULL OR salida >= entrada)
                );
                CREATE INDEX IF NOT EXISTS idx_fichajes_usuario ON fichajes (usuario, entrada);
                CREATE UNIQUE INDEX IF NOT EXISTS uq_fichajes_abierto ON fichajes (usuario) WHERE salida IS NULL"),

            // Fotos e iconos de la carta y tarifas (listas de precios: terraza, happy hour…).
            // Las fotos van en su propia tabla: la limpieza de fotos de la página web no las toca.
            ("cafe_tarifas_fotos", @"
                CREATE TABLE IF NOT EXISTS cafe_imagenes (
                    id        INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    tipo      VARCHAR(30) NOT NULL,
                    contenido BYTEA       NOT NULL,
                    fecha     TIMESTAMP   NOT NULL DEFAULT NOW()
                );
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS imagen_id INTEGER;
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS icono     VARCHAR(16);
                CREATE TABLE IF NOT EXISTS tarifas (
                    id     INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre VARCHAR(60) NOT NULL,
                    color  VARCHAR(7),
                    orden  INTEGER     NOT NULL DEFAULT 0,
                    activo BOOLEAN     NOT NULL DEFAULT true
                );
                CREATE TABLE IF NOT EXISTS tarifa_precios (
                    tarifa_id   INTEGER       NOT NULL REFERENCES tarifas(id)   ON DELETE CASCADE,
                    producto_id INTEGER       NOT NULL REFERENCES productos(id) ON DELETE CASCADE,
                    precio      NUMERIC(10,2) NOT NULL CHECK (precio >= 0),
                    PRIMARY KEY (tarifa_id, producto_id)
                );
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS tarifa VARCHAR(60)"),
            ("cafe_fotos_categorias", @"
                ALTER TABLE categorias ADD COLUMN IF NOT EXISTS imagen_id INTEGER;
                ALTER TABLE categorias ADD COLUMN IF NOT EXISTS icono     VARCHAR(16)"),
            ("cafe_extras", @"
                -- Opciones de los productos (leche, tamaño, extras… y los menús)
                CREATE TABLE IF NOT EXISTS cafe_opcion_grupos (
                    id          INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre      VARCHAR(60) NOT NULL,
                    obligatorio BOOLEAN     NOT NULL DEFAULT false,
                    multiple    BOOLEAN     NOT NULL DEFAULT false,
                    orden       INTEGER     NOT NULL DEFAULT 0
                );
                CREATE TABLE IF NOT EXISTS cafe_opciones (
                    id       INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    grupo_id INTEGER       NOT NULL REFERENCES cafe_opcion_grupos(id) ON DELETE CASCADE,
                    nombre   VARCHAR(60)   NOT NULL,
                    precio   NUMERIC(10,2) NOT NULL DEFAULT 0 CHECK (precio >= 0),
                    orden    INTEGER       NOT NULL DEFAULT 0,
                    activo   BOOLEAN       NOT NULL DEFAULT true
                );
                CREATE TABLE IF NOT EXISTS cafe_producto_grupos (
                    producto_id INTEGER NOT NULL REFERENCES productos(id)          ON DELETE CASCADE,
                    grupo_id    INTEGER NOT NULL REFERENCES cafe_opcion_grupos(id) ON DELETE CASCADE,
                    PRIMARY KEY (producto_id, grupo_id)
                );
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS a_cocina BOOLEAN NOT NULL DEFAULT false;
                ALTER TABLE productos ADD COLUMN IF NOT EXISTS sella    BOOLEAN NOT NULL DEFAULT false;

                -- Mesas y cuentas abiertas
                CREATE TABLE IF NOT EXISTS cafe_mesas (
                    id     INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre VARCHAR(40) NOT NULL,
                    zona   VARCHAR(40),
                    orden  INTEGER     NOT NULL DEFAULT 0,
                    activo BOOLEAN     NOT NULL DEFAULT true
                );
                CREATE TABLE IF NOT EXISTS cafe_cuentas (
                    id        INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    mesa_id   INTEGER     REFERENCES cafe_mesas(id) ON DELETE SET NULL,
                    nombre    VARCHAR(60) NOT NULL,
                    tarifa_id INTEGER,
                    usuario   VARCHAR(100),
                    apertura  TIMESTAMP   NOT NULL DEFAULT LOCALTIMESTAMP,
                    cierre    TIMESTAMP,
                    estado    VARCHAR(12) NOT NULL DEFAULT 'abierta'
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ux_cafe_cuentas_mesa ON cafe_cuentas (mesa_id)
                    WHERE estado = 'abierta' AND mesa_id IS NOT NULL;
                CREATE TABLE IF NOT EXISTS cafe_cuenta_lineas (
                    id          INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    cuenta_id   INTEGER      NOT NULL REFERENCES cafe_cuentas(id) ON DELETE CASCADE,
                    producto_id INTEGER      NOT NULL REFERENCES productos(id),
                    cantidad    INTEGER      NOT NULL CHECK (cantidad BETWEEN 1 AND 999),
                    opciones    INTEGER[]    NOT NULL DEFAULT '{}',
                    nota        VARCHAR(120),
                    enviada     BOOLEAN      NOT NULL DEFAULT false,
                    usuario     VARCHAR(100),
                    fecha       TIMESTAMP    NOT NULL DEFAULT LOCALTIMESTAMP
                );

                -- Comandas para la cocina
                CREATE TABLE IF NOT EXISTS cafe_comandas (
                    id        INTEGER     GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    origen    VARCHAR(80) NOT NULL,
                    cuenta_id INTEGER,
                    venta_id  INTEGER,
                    usuario   VARCHAR(100),
                    fecha     TIMESTAMP   NOT NULL DEFAULT LOCALTIMESTAMP,
                    estado    VARCHAR(12) NOT NULL DEFAULT 'pendiente',
                    listo     TIMESTAMP
                );
                CREATE TABLE IF NOT EXISTS cafe_comanda_lineas (
                    id          INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    comanda_id  INTEGER      NOT NULL REFERENCES cafe_comandas(id) ON DELETE CASCADE,
                    descripcion VARCHAR(300) NOT NULL,
                    cantidad    INTEGER      NOT NULL,
                    nota        VARCHAR(120)
                );
                CREATE INDEX IF NOT EXISTS ix_cafe_comandas_estado ON cafe_comandas (estado, fecha);

                -- Tarjeta de fidelidad
                CREATE TABLE IF NOT EXISTS cafe_clientes (
                    id       INTEGER      GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre   VARCHAR(100) NOT NULL,
                    telefono VARCHAR(20)  NOT NULL,
                    sellos   INTEGER      NOT NULL DEFAULT 0 CHECK (sellos >= 0),
                    regalos  INTEGER      NOT NULL DEFAULT 0,
                    alta     TIMESTAMP    NOT NULL DEFAULT LOCALTIMESTAMP
                );
                CREATE UNIQUE INDEX IF NOT EXISTS ux_cafe_clientes_tel ON cafe_clientes (telefono);
                CREATE TABLE IF NOT EXISTS cafe_fidelidad_mov (
                    id         INTEGER   GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    cliente_id INTEGER   NOT NULL REFERENCES cafe_clientes(id) ON DELETE CASCADE,
                    venta_id   INTEGER,
                    sellos     INTEGER   NOT NULL,
                    regalos    INTEGER   NOT NULL DEFAULT 0,
                    fecha      TIMESTAMP NOT NULL DEFAULT LOCALTIMESTAMP
                );

                -- Ingredientes, recetas y movimientos de stock
                CREATE TABLE IF NOT EXISTS cafe_ingredientes (
                    id     INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    nombre VARCHAR(80)   NOT NULL,
                    unidad VARCHAR(10)   NOT NULL DEFAULT 'ud',
                    stock  NUMERIC(12,3) NOT NULL DEFAULT 0,
                    minimo NUMERIC(12,3) NOT NULL DEFAULT 0,
                    coste  NUMERIC(12,4) NOT NULL DEFAULT 0 CHECK (coste >= 0)
                );
                CREATE TABLE IF NOT EXISTS cafe_recetas (
                    producto_id    INTEGER       NOT NULL REFERENCES productos(id)         ON DELETE CASCADE,
                    ingrediente_id INTEGER       NOT NULL REFERENCES cafe_ingredientes(id) ON DELETE CASCADE,
                    cantidad       NUMERIC(12,3) NOT NULL CHECK (cantidad > 0),
                    PRIMARY KEY (producto_id, ingrediente_id)
                );
                CREATE TABLE IF NOT EXISTS cafe_stock_mov (
                    id             INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    ingrediente_id INTEGER       NOT NULL REFERENCES cafe_ingredientes(id) ON DELETE CASCADE,
                    cantidad       NUMERIC(12,3) NOT NULL,
                    motivo         VARCHAR(20)   NOT NULL,
                    venta_id       INTEGER,
                    usuario        VARCHAR(100),
                    nota           VARCHAR(200),
                    fecha          TIMESTAMP     NOT NULL DEFAULT LOCALTIMESTAMP
                );
                CREATE INDEX IF NOT EXISTS ix_cafe_stock_mov_venta ON cafe_stock_mov (venta_id);

                -- Propinas (aparte de la venta: no llevan IVA)
                CREATE TABLE IF NOT EXISTS cafe_propinas (
                    id       INTEGER       GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
                    venta_id INTEGER       NOT NULL UNIQUE,
                    importe  NUMERIC(10,2) NOT NULL CHECK (importe > 0),
                    metodo   VARCHAR(20)   NOT NULL,
                    usuario  VARCHAR(100),
                    fecha    TIMESTAMP     NOT NULL DEFAULT LOCALTIMESTAMP,
                    anulada  BOOLEAN       NOT NULL DEFAULT false
                );

                -- Tarifas con horario (happy hour automático)
                ALTER TABLE tarifas ADD COLUMN IF NOT EXISTS hora_desde TIME;
                ALTER TABLE tarifas ADD COLUMN IF NOT EXISTS hora_hasta TIME;
                ALTER TABLE tarifas ADD COLUMN IF NOT EXISTS dias       SMALLINT NOT NULL DEFAULT 127"),
            ("cafe_nombre_ar", @"
                -- Marruecos: la carta en francés y en árabe
                ALTER TABLE productos  ADD COLUMN IF NOT EXISTS nombre_ar VARCHAR(200);
                ALTER TABLE categorias ADD COLUMN IF NOT EXISTS nombre_ar VARCHAR(100)"),
            ("cafe_consumo_referencia", @"
                -- Barra, para llevar o mesa; y nº de autorización del datáfono
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS consumo         VARCHAR(10);
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS referencia_pago VARCHAR(40);
                -- Para el ticket de cafetería: mesa o cuenta, dinero entregado y propina
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS mesa      VARCHAR(60);
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS entregado NUMERIC(10,2);
                ALTER TABLE ventas ADD COLUMN IF NOT EXISTS propina   NUMERIC(10,2)"),
        };

        foreach (var (name, sql) in steps)
        {
            try { await conn.ExecuteAsync(sql); logger?.LogInformation("[Tenant] OK: {Step}", name); }
            catch (Exception ex)
            {
                logger?.LogError(ex, "[Tenant] ERROR {Step}: {Msg}", name, ex.Message);
                if (abortarSiFalla) throw;
            }
        }
    }

    // ════════════════════════════════════════════════════════════════
    // Seed de configuración para empresa raíz (Doctor Móvil)
    // ════════════════════════════════════════════════════════════════
    private static async Task SeedEmpresaConfigAsync(IDbConnection conn, ILogger? logger)
    {
        var clausulaRep =
            "*Conforme a los arts. 17 y 18 TRLGDCU (Ley 1/2007) y art. 54 Código de Comercio:\n" +
            "1. Presupuesto previo obligatorio. La aceptación de la reparación implica vinculación al mismo.\n" +
            "2. Si no se autoriza la reparación o se rechaza tras inicio, se adeudarán 15 € (IVA no incluido) " +
            "por diagnóstico y manipulación (art. 7.2 TRLGDCU).\n" +
            "3. Depósito máximo 30 días naturales desde el aviso de finalización. Pasado ese plazo, el terminal " +
            "se considerará abandonado (art. 616 Código Civil en relación con el art. 54 Código de Comercio), " +
            "pudiendo ser vendido o reciclado sin derecho a reclamación posterior.";

        await UpsertConfigAsync(conn, logger, new (string, string, string)[]
        {
            ("empresa_nombre",    "DOCTOR MOVIL",                         "Nombre comercial"),
            ("empresa_cif",       "54801248E",                             "CIF / NIF"),
            ("empresa_telefono",  "624568022",                             "Teléfono de contacto"),
            ("empresa_direccion", "PLAZA CHICA 10",                        "Dirección"),
            ("empresa_ciudad",    "SAN JAVIER",                            "Ciudad"),
            ("empresa_cp",        "30730",                                  "Código postal"),
            ("empresa_email",     "doctormovil20@gmail.com",               "Email de empresa"),
            ("empresa_web",       "https://www.doctormovil.es/i",          "Sitio web"),
            ("empresa_logo",      "logos/logo.png",                        "Logo (ruta relativa a wwwroot)"),
            ("factura_pie_texto", "Gracias por confiar en doctor movil Reparaciones 624568022", "Pie de factura"),
            ("iva_porcentaje",    "21",                                     "IVA por defecto (%)"),
            ("ticket_formato",    "a4",                                     "Formato de impresión"),
            ("ticket_mostrar_qr", "true",                                   "Mostrar QR en tickets"),
            ("ticket_clausula_reparacion", clausulaRep,                    "Cláusula de reparación"),
            ("ticket_clausula_recogida",   "",                              "Condiciones de recogida"),
            ("empresa_url_publica",        "",                              "URL backend para links WhatsApp"),
            ("empresa_url_portal",         "",                              "URL frontend para QR portal cliente"),
            ("smtp_from_name",    "doctor movil",                           "Nombre remitente email"),
            ("smtp_from_email",   "doctormovil20@gmail.com",               "Email remitente"),
            ("smtp_host",         "smtp.gmail.com",                         "Servidor SMTP"),
            ("smtp_puerto",       "587",                                     "Puerto SMTP"),
            ("smtp_ssl",          "true",                                    "Usar SSL/TLS"),
            ("wa_msg_entrada",    "¡Hola {nombre}! Hemos recibido tu {dispositivo} en DOCTOR MOVIL. Orden #{orden}.\n🔗 Estado: {link_portal}", "WA — entrada registrada"),
            ("wa_msg_listo",      "¡Hola {nombre}! Tu {dispositivo} ya está listo. Orden #{orden} · {precio}€.\n🔗 Ver estado: {link_portal}", "WA — listo para recoger"),
            ("wa_msg_recordatorio","Hola {nombre}, tu {dispositivo} (Orden #{orden}) pendiente de recoger. Importe: {precio}€.\n🔗 Ver estado: {link_portal}", "WA — recordatorio"),
            ("whatsapp_activo",      "false", "Activar WhatsApp"),
            ("twilio_account_sid",   "",      "Twilio Account SID"),
            ("twilio_whatsapp_from", "whatsapp:+14155238886", "Número remitente WhatsApp (sandbox)"),
            ("twilio_content_sid",   "",      "ContentSid plantilla WhatsApp"),
            ("recordatorio_activo",  "true",  "Activar recordatorios"),
            ("recordatorio_dias",    "3",     "Días para recordatorio"),
            ("caja_activa",          "true",  "Módulo caja/TPV activo"),
            ("garantia_meses_defecto","12",   "Meses garantía por defecto"),
        });

        // Web de la tienda: la antigua (doctormovilsj.com) ya no existe y /inicio pasa a la dirección corta /i.
        // Se hace una sola vez (marca migracion_web_corta) para que luego se pueda cambiar a mano en Empresa → Web.
        var webCambiadas = await conn.ExecuteAsync(@"
            UPDATE configuracion SET valor = 'https://www.doctormovil.es/i'
            WHERE clave = 'empresa_web'
              AND NOT EXISTS (SELECT 1 FROM configuracion WHERE clave = 'migracion_web_corta')
              AND (valor ILIKE '%doctormovilsj%' OR valor ILIKE '%doctormovil.es/inicio%')");
        await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion)
            VALUES ('migracion_web_corta', 'hecha', 'Interna: web de la tienda pasada a /i')
            ON CONFLICT (clave) DO NOTHING");
        if (webCambiadas > 0) logger?.LogInformation("[DbMigrator] Web de la tienda cambiada a https://www.doctormovil.es/i");

        // Horario de la tienda (una sola vez, marca migracion_horario_tienda): L–V 10:30–14:00 y 17:00–20:30,
        // sábado solo por la mañana. Después se cambia en Empresa → Página web.
        var horarioPuesto = await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion)
            VALUES ('migracion_horario_tienda', 'hecha', 'Interna: horario de la tienda puesto')
            ON CONFLICT (clave) DO NOTHING");
        if (horarioPuesto > 0)
        {
            foreach (var (clave, valor, desc) in new[]
            {
                ("cita_franjas",        "10:30-14:00,17:00-20:30", "Horario de apertura / citas"),
                ("cita_franjas_sabado", "10:30-14:00",             "Horario del sábado"),
                ("cita_dias",           "1,2,3,4,5,6",             "Días de apertura"),
            })
                await conn.ExecuteAsync(@"
                    INSERT INTO configuracion (clave, valor, descripcion) VALUES (@clave, @valor, @desc)
                    ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor", new { clave, valor, desc });
            logger?.LogInformation("[DbMigrator] Horario de la tienda puesto");
        }

        // Horario de verano (una sola vez): entre semana por la tarde hasta las 21:30
        var veranoPuesto = await conn.ExecuteAsync(@"
            INSERT INTO configuracion (clave, valor, descripcion)
            VALUES ('migracion_horario_verano', 'hecha', 'Interna: horario de verano puesto')
            ON CONFLICT (clave) DO NOTHING");
        if (veranoPuesto > 0)
        {
            await conn.ExecuteAsync(@"
                INSERT INTO configuracion (clave, valor, descripcion)
                VALUES ('cita_franjas_verano', '10:30-14:00,17:00-21:30', 'Horario de verano (entre semana)')
                ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor");
            logger?.LogInformation("[DbMigrator] Horario de verano puesto");
        }

        // Logo: si el archivo configurado ya no está (p. ej. se subió en un servidor que no guarda archivos
        // entre versiones), se usa el logo que viene con el programa.
        var logoCfg = await conn.ExecuteScalarAsync<string?>("SELECT valor FROM configuracion WHERE clave = 'empresa_logo'");
        var webRoot = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        if (!string.IsNullOrWhiteSpace(logoCfg) && Directory.Exists(webRoot) && !File.Exists(Path.Combine(webRoot, logoCfg)))
        {
            var disponible = new[] { "logos/logo.png", "logos/logo.jpeg" }.FirstOrDefault(l => File.Exists(Path.Combine(webRoot, l)));
            if (disponible != null && disponible != logoCfg)
            {
                await conn.ExecuteAsync("UPDATE configuracion SET valor = @V WHERE clave = 'empresa_logo'", new { V = disponible });
                logger?.LogInformation("[DbMigrator] Logo {Logo} no encontrado: se usa {Disponible}", logoCfg, disponible);
            }
        }

        logger?.LogInformation("[DbMigrator] Seed configuracion DOCTOR MOVIL OK");
    }

    // ════════════════════════════════════════════════════════════════
    // Seed genérico para nuevas empresas
    // ════════════════════════════════════════════════════════════════
    public static async Task SeedConfigDefaultAsync(IDbConnection conn, string nombreEmpresa, ILogger? logger,
                                                    string idioma = "es", string? pais = null)
    {
        // Los textos de ejemplo (pie de factura, mensajes de WhatsApp) en el idioma de la empresa
        var ejemplo = CellApi.Services.Textos.TextosDeEjemplo(idioma, nombreEmpresa);

        await UpsertConfigAsync(conn, logger, new (string, string, string)[]
        {
            ("idioma",            CellApi.Services.Textos.Normalizar(idioma), "Idioma de documentos y portal"),
            ("empresa_pais",      pais ?? "",     "País"),
            ("empresa_nombre",    nombreEmpresa,  "Nombre comercial"),
            ("empresa_cif",       "",             "CIF / NIF"),
            ("empresa_telefono",  "",             "Teléfono de contacto"),
            ("empresa_direccion", "",             "Dirección"),
            ("empresa_ciudad",    "",             "Ciudad"),
            ("empresa_cp",        "",             "Código postal"),
            ("empresa_email",     "",             "Email de empresa"),
            ("empresa_web",       "",             "Sitio web"),
            ("empresa_logo",      "",             "Logo (ruta relativa a wwwroot)"),
            ("factura_pie_texto", ejemplo["factura_pie_texto"], "Pie de factura"),
            ("iva_porcentaje",    "21",           "IVA por defecto (%)"),
            ("ticket_formato",    "a4",           "Formato de impresión"),
            ("ticket_mostrar_qr", "true",         "Mostrar QR en tickets"),
            ("ticket_clausula_reparacion", "",    "Cláusula de reparación"),
            ("ticket_clausula_recogida",   "",    "Condiciones de recogida"),
            ("empresa_url_publica",        "",    "URL backend"),
            ("empresa_url_portal",         "",    "URL portal cliente"),
            ("wa_msg_entrada",     ejemplo["wa_msg_entrada"], "WA — entrada"),
            ("wa_msg_listo",       ejemplo["wa_msg_listo"], "WA — listo"),
            ("wa_msg_recordatorio",  ejemplo["wa_msg_recordatorio"], "WA — recordatorio"),
            ("whatsapp_activo",      "false", "Activar WhatsApp"),
            ("twilio_account_sid",   "",      "Twilio Account SID"),
            ("twilio_whatsapp_from", "",      "Número remitente WhatsApp"),
            ("twilio_content_sid",   "",      "ContentSid plantilla WhatsApp"),
            ("recordatorio_activo",  "true",  "Activar recordatorios"),
            ("recordatorio_dias",    "3",     "Días para recordatorio"),
            ("caja_activa",          "true",  "Módulo caja/TPV activo"),
            ("garantia_meses_defecto","12",   "Meses garantía por defecto"),
            ("smtp_host",         "smtp.gmail.com", "Servidor SMTP"),
            ("smtp_puerto",       "587",             "Puerto SMTP"),
            ("smtp_ssl",          "true",            "Usar SSL/TLS"),
        });

        logger?.LogInformation("[DbMigrator] Seed configuracion '{Nombre}' OK", nombreEmpresa);
    }

    // ════════════════════════════════════════════════════════════════
    // Helper: INSERT ... ON CONFLICT
    // ════════════════════════════════════════════════════════════════
    // Solo rellena las claves que falten: nunca pisa lo que el usuario haya guardado
    private static async Task UpsertConfigAsync(
        IDbConnection conn, ILogger? logger,
        IEnumerable<(string clave, string valor, string desc)> datos)
    {
        const string sql = @"
            INSERT INTO configuracion (clave, valor, descripcion) VALUES (@Clave, @Valor, @Desc)
            ON CONFLICT (clave) DO NOTHING";

        foreach (var (clave, valor, desc) in datos)
        {
            try { await conn.ExecuteAsync(sql, new { Clave = clave, Valor = valor, Desc = desc }); }
            catch (Exception ex) { logger?.LogError(ex, "[Config] Error seed {Clave}", clave); }
        }
    }

    // ════════════════════════════════════════════════════════════════
    // Sincroniza variables de entorno → configuracion (empresa raíz)
    // ════════════════════════════════════════════════════════════════
    private static async Task SyncEnvVarsAsync(IDbConnection conn, ILogger? logger)
    {
        var vars = new Dictionary<string, string?>
        {
            ["smtp_host"]        = Environment.GetEnvironmentVariable("SMTP_HOST"),
            ["smtp_puerto"]      = Environment.GetEnvironmentVariable("SMTP_PUERTO"),
            ["smtp_ssl"]         = Environment.GetEnvironmentVariable("SMTP_SSL"),
            ["smtp_usuario"]     = Environment.GetEnvironmentVariable("SMTP_USUARIO"),
            ["smtp_password"]    = Environment.GetEnvironmentVariable("SMTP_PASSWORD"),
            ["smtp_from_name"]   = Environment.GetEnvironmentVariable("SMTP_FROM_NAME"),
            ["smtp_from_email"]  = Environment.GetEnvironmentVariable("SMTP_FROM_EMAIL"),
            ["empresa_nombre"]   = Environment.GetEnvironmentVariable("EMPRESA_NOMBRE"),
            ["empresa_cif"]      = Environment.GetEnvironmentVariable("EMPRESA_CIF"),
            ["empresa_telefono"] = Environment.GetEnvironmentVariable("EMPRESA_TELEFONO"),
            ["empresa_direccion"]= Environment.GetEnvironmentVariable("EMPRESA_DIRECCION"),
            ["empresa_ciudad"]   = Environment.GetEnvironmentVariable("EMPRESA_CIUDAD"),
            ["empresa_cp"]       = Environment.GetEnvironmentVariable("EMPRESA_CP"),
            ["empresa_email"]    = Environment.GetEnvironmentVariable("EMPRESA_EMAIL"),
            ["empresa_url_publica"] = Environment.GetEnvironmentVariable("EMPRESA_URL_PUBLICA"),
            ["empresa_url_portal"]  = Environment.GetEnvironmentVariable("EMPRESA_URL_PORTAL"),
            ["twilio_account_sid"]  = Environment.GetEnvironmentVariable("TWILIO_ACCOUNT_SID"),
            ["twilio_auth_token"]   = Environment.GetEnvironmentVariable("TWILIO_AUTH_TOKEN"),
            ["twilio_whatsapp_from"]= Environment.GetEnvironmentVariable("TWILIO_WHATSAPP_FROM"),
            ["twilio_content_sid"]  = Environment.GetEnvironmentVariable("TWILIO_CONTENT_SID"),
        };

        const string sql = @"
            INSERT INTO configuracion (clave, valor) VALUES (@Clave, @Valor)
            ON CONFLICT (clave) DO UPDATE SET valor = EXCLUDED.valor";
        foreach (var (clave, valor) in vars)
        {
            if (string.IsNullOrEmpty(valor)) continue;
            try { await conn.ExecuteAsync(sql, new { Clave = clave, Valor = valor }); }
            catch (Exception ex) { logger?.LogError(ex, "[EnvSync] Error {Clave}", clave); }
        }
    }
}
