-- ============================================================================
-- Migração: padrão de rastreio — os_numero (contexto ou denormalizado) e
--           persistido_em (instante em que o registro foi gravado/atualizado).
-- Idempotente: pode ser executada mais de uma vez no mesmo banco.
-- SQL Server 2008+ (usa COL_LENGTH; DATETIME2).
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ---------- Helpers: adicionar coluna se ausente ---------- */

IF COL_LENGTH('dbo.cliente', 'os_numero') IS NULL
BEGIN
    ALTER TABLE dbo.cliente ADD os_numero NVARCHAR(32) NULL;
END
GO

IF COL_LENGTH('dbo.cliente', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.cliente ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.cliente SET persistido_em = criado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.cliente', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'cliente' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.cliente ADD CONSTRAINT DF_cliente_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.cliente') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.cliente ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.maquina', 'os_numero') IS NULL
BEGIN
    ALTER TABLE dbo.maquina ADD os_numero NVARCHAR(32) NULL;
END
GO

IF COL_LENGTH('dbo.maquina', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.maquina ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.maquina SET persistido_em = ultimo_contato_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.maquina', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'maquina' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.maquina ADD CONSTRAINT DF_maquina_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.maquina') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.maquina ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.ordem_servico', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.ordem_servico ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.ordem_servico SET persistido_em = aberto_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.ordem_servico', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'ordem_servico' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.ordem_servico ADD CONSTRAINT DF_os_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.ordem_servico') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.ordem_servico ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.os_produto_requerido (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        os_numero NVARCHAR(32) NOT NULL,
        produto_id INT NOT NULL,
        obrigatorio BIT NOT NULL CONSTRAINT DF_ospr_obr DEFAULT (1),
        criado_em DATETIME2(0) NOT NULL CONSTRAINT DF_ospr_criado DEFAULT (SYSUTCDATETIME()),
        ativo BIT NOT NULL CONSTRAINT DF_ospr_ativo DEFAULT (1),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_ospr_persist DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_ospr_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_ospr_prod FOREIGN KEY (produto_id) REFERENCES dbo.produto_software(id),
        CONSTRAINT UK_os_produto_requerido UNIQUE (os_numero, produto_id)
    );
    CREATE INDEX IX_os_prod_req_os ON dbo.os_produto_requerido(os_numero);
    CREATE INDEX IX_os_prod_req_prod ON dbo.os_produto_requerido(produto_id);
END
GO

IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.os_produto_requerido', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.os_produto_requerido ADD persistido_em DATETIME2(0) NULL;
END
GO

IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NOT NULL
BEGIN
    UPDATE dbo.os_produto_requerido SET persistido_em = criado_em WHERE persistido_em IS NULL;
END
GO

IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NOT NULL
   AND COL_LENGTH('dbo.os_produto_requerido', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1
       FROM sys.default_constraints AS dc
       INNER JOIN sys.columns AS col
           ON col.object_id = dc.parent_object_id
          AND col.column_id = dc.parent_column_id
       WHERE dc.parent_object_id = OBJECT_ID(N'dbo.os_produto_requerido')
         AND col.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.os_produto_requerido ADD CONSTRAINT DF_ospr_persist DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NOT NULL
   AND EXISTS (
       SELECT 1 FROM sys.columns
       WHERE object_id = OBJECT_ID(N'dbo.os_produto_requerido') AND name = N'persistido_em' AND is_nullable = 1
   )
BEGIN
    ALTER TABLE dbo.os_produto_requerido ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.os_maquina', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.os_maquina ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.os_maquina SET persistido_em = data_vinculo WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.os_maquina', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'os_maquina' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.os_maquina ADD CONSTRAINT DF_osm_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.os_maquina') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.os_maquina ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.sessao_execucao', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.sessao_execucao ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.sessao_execucao SET persistido_em = iniciado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.sessao_execucao', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'sessao_execucao' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.sessao_execucao ADD CONSTRAINT DF_sess_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.sessao_execucao') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.sessao_execucao ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.interacao', 'os_numero') IS NULL
BEGIN
    ALTER TABLE dbo.interacao ADD os_numero NVARCHAR(32) NULL;
END
GO

UPDATE i
SET i.os_numero = s.os_numero
FROM dbo.interacao AS i
INNER JOIN dbo.sessao_execucao AS s ON s.id = i.sessao_id
WHERE i.os_numero IS NULL;
GO

IF COL_LENGTH('dbo.interacao', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.interacao ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.interacao SET persistido_em = criado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.interacao', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'interacao' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.interacao ADD CONSTRAINT DF_int_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.interacao') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.interacao ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.interacao', 'os_numero') IS NOT NULL
   AND EXISTS (SELECT 1 FROM sys.columns WHERE object_id = OBJECT_ID(N'dbo.interacao') AND name = N'os_numero' AND is_nullable = 1)
BEGIN
    ALTER TABLE dbo.interacao ALTER COLUMN os_numero NVARCHAR(32) NOT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_int_os'
)
BEGIN
    ALTER TABLE dbo.interacao ADD CONSTRAINT FK_int_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero);
END
GO

IF COL_LENGTH('dbo.produto_software', 'os_numero') IS NULL
BEGIN
    ALTER TABLE dbo.produto_software ADD os_numero NVARCHAR(32) NULL;
END
GO

IF COL_LENGTH('dbo.produto_software', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.produto_software ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.produto_software SET persistido_em = SYSUTCDATETIME() WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.produto_software', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'produto_software' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.produto_software ADD CONSTRAINT DF_prod_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.produto_software') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.produto_software ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.maquina_produto_inventario', 'os_numero') IS NULL
BEGIN
    ALTER TABLE dbo.maquina_produto_inventario ADD os_numero NVARCHAR(32) NULL;
END
GO

UPDATE mpi
SET mpi.os_numero = x.os_numero
FROM dbo.maquina_produto_inventario AS mpi
OUTER APPLY (
    SELECT TOP 1 om.os_numero
    FROM dbo.os_maquina AS om
    WHERE om.maquina_id = mpi.maquina_id AND om.ativo = 1
    ORDER BY om.data_vinculo DESC, om.id DESC
) AS x(os_numero)
WHERE mpi.os_numero IS NULL AND x.os_numero IS NOT NULL;
GO

IF COL_LENGTH('dbo.maquina_produto_inventario', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.maquina_produto_inventario ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.maquina_produto_inventario SET persistido_em = detetado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.maquina_produto_inventario', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'maquina_produto_inventario' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.maquina_produto_inventario ADD CONSTRAINT DF_mpi_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.maquina_produto_inventario') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.maquina_produto_inventario ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_mpi_os' AND object_id = OBJECT_ID(N'dbo.maquina_produto_inventario'))
BEGIN
    CREATE INDEX IX_mpi_os ON dbo.maquina_produto_inventario(os_numero);
END
GO

IF COL_LENGTH('dbo.sessao_instalacao', 'os_numero') IS NULL
BEGIN
    ALTER TABLE dbo.sessao_instalacao ADD os_numero NVARCHAR(32) NULL;
END
GO

IF COL_LENGTH('dbo.sessao_instalacao', 'maquina_id') IS NULL
BEGIN
    ALTER TABLE dbo.sessao_instalacao ADD maquina_id INT NULL;
END
GO

UPDATE si
SET si.os_numero = s.os_numero,
    si.maquina_id = s.maquina_id
FROM dbo.sessao_instalacao AS si
INNER JOIN dbo.sessao_execucao AS s ON s.id = si.sessao_id
WHERE si.os_numero IS NULL OR si.maquina_id IS NULL;
GO

IF COL_LENGTH('dbo.sessao_instalacao', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.sessao_instalacao ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.sessao_instalacao SET persistido_em = executado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.sessao_instalacao', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'sessao_instalacao' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.sessao_instalacao ADD CONSTRAINT DF_sins_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.sessao_instalacao') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.sessao_instalacao ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.sessao_instalacao') AND name = N'maquina_id' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.sessao_instalacao ALTER COLUMN maquina_id INT NOT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_sins_maq'
)
BEGIN
    ALTER TABLE dbo.sessao_instalacao ADD CONSTRAINT FK_sins_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id);
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.sessao_instalacao') AND name = N'os_numero' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.sessao_instalacao ALTER COLUMN os_numero NVARCHAR(32) NOT NULL;
END
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_sins_os'
)
BEGIN
    ALTER TABLE dbo.sessao_instalacao ADD CONSTRAINT FK_sins_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_sins_os' AND object_id = OBJECT_ID(N'dbo.sessao_instalacao'))
BEGIN
    CREATE INDEX IX_sins_os ON dbo.sessao_instalacao(os_numero, executado_em);
END
GO

IF COL_LENGTH('dbo.relatorio_hardware', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.relatorio_hardware ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.relatorio_hardware SET persistido_em = coletado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.relatorio_hardware', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'relatorio_hardware' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.relatorio_hardware ADD CONSTRAINT DF_rhw_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.relatorio_hardware') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.relatorio_hardware ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.relatorio_cpuz', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.relatorio_cpuz ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.relatorio_cpuz SET persistido_em = gerado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.relatorio_cpuz', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'relatorio_cpuz' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.relatorio_cpuz ADD CONSTRAINT DF_rcpu_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.relatorio_cpuz') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.relatorio_cpuz ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

IF COL_LENGTH('dbo.relatorio_cpuz_detalhe', 'persistido_em') IS NULL
BEGIN
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD persistido_em DATETIME2(0) NULL;
END
GO

UPDATE dbo.relatorio_cpuz_detalhe SET persistido_em = relatorio_gerado_em WHERE persistido_em IS NULL;
GO

IF COL_LENGTH('dbo.relatorio_cpuz_detalhe', 'persistido_em') IS NOT NULL
   AND NOT EXISTS (
       SELECT 1 FROM sys.default_constraints dc
       INNER JOIN sys.columns c ON c.default_object_id = dc.object_id
       INNER JOIN sys.tables t ON t.object_id = c.object_id
       WHERE t.name = N'relatorio_cpuz_detalhe' AND c.name = N'persistido_em'
   )
BEGIN
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD CONSTRAINT DF_rcpud_persistido_em DEFAULT (SYSUTCDATETIME()) FOR persistido_em;
END
GO

IF EXISTS (
    SELECT 1 FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.relatorio_cpuz_detalhe') AND name = N'persistido_em' AND is_nullable = 1
)
BEGIN
    ALTER TABLE dbo.relatorio_cpuz_detalhe ALTER COLUMN persistido_em DATETIME2(0) NOT NULL;
END
GO

-- Legado não usado pelo fluxo actual (CPU-Z usa relatorio_cpuz + relatorio_cpuz_detalhe).
IF OBJECT_ID('dbo.relatorio_cpuz_campo', 'U') IS NOT NULL
    DROP TABLE dbo.relatorio_cpuz_campo;
GO
IF OBJECT_ID('dbo.relatorio_hwmonitor', 'U') IS NOT NULL
    DROP TABLE dbo.relatorio_hwmonitor;
GO
IF OBJECT_ID('dbo.relatorio_memoria', 'U') IS NOT NULL
    DROP TABLE dbo.relatorio_memoria;
GO
