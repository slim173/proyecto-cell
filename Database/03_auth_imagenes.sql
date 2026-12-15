-- ============================================================
-- MIGRACIÓN 03: Módulo de autenticación + Imágenes reparación
-- Ejecutar DESPUÉS de 01_schema.sql
-- ============================================================

-- ── Tabla usuarios ──────────────────────────────────────────
CREATE TABLE IF NOT EXISTS usuarios (
    id               INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    nombre           VARCHAR(100)  NOT NULL,
    username         VARCHAR(50)   NOT NULL UNIQUE,
    password_hash    VARCHAR(255)  NOT NULL,
    activo           BOOLEAN       NOT NULL DEFAULT true,
    fecha_creacion   TIMESTAMPTZ   NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_usuarios_username ON usuarios(username);

-- ── Usuario inicial ─────────────────────────────────────────
-- No se crea aquí: si no hay ningún usuario, la API crea "admin" al arrancar, con la contraseña de
-- la variable ADMIN_PASSWORD o una aleatoria (ver CREDENCIALES-INICIALES.txt junto a CellApi.exe).

-- ── Tabla imágenes de reparación ────────────────────────────
CREATE TABLE IF NOT EXISTS reparacion_imagenes (
    id              INTEGER GENERATED ALWAYS AS IDENTITY PRIMARY KEY,
    reparacion_id   INTEGER      NOT NULL REFERENCES reparaciones(id) ON DELETE CASCADE,
    ruta_imagen     VARCHAR(500) NOT NULL,
    nombre_archivo  VARCHAR(255),
    fecha           TIMESTAMPTZ  NOT NULL DEFAULT NOW()
);

CREATE INDEX IF NOT EXISTS idx_reparacion_imagenes_rep ON reparacion_imagenes(reparacion_id);

-- ── Verificación ────────────────────────────────────────────
SELECT 'usuarios' AS tabla, COUNT(*) FROM usuarios
UNION ALL
SELECT 'reparacion_imagenes', COUNT(*) FROM reparacion_imagenes;
