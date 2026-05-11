-- ============================================================================
-- Migração: vínculo explícito do detalhe CPU-Z com sessão, OS, máquina e instante.
-- Execute na base já existente (ex.: compuword) antes de subir a API atualizada.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF COL_LENGTH('dbo.relatorio_cpuz_detalhe', 'sessao_id') IS NULL
BEGIN
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD sessao_id BIGINT NULL;
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD maquina_id INT NULL;
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD relatorio_gerado_em DATETIME2(0) NULL;
END
GO

UPDATE d
SET
    sessao_id = r.sessao_id,
    maquina_id = r.maquina_id,
    relatorio_gerado_em = r.gerado_em,
    os_numero = COALESCE(NULLIF(LTRIM(RTRIM(d.os_numero)), ''), r.os_numero)
FROM dbo.relatorio_cpuz_detalhe AS d
INNER JOIN dbo.relatorio_cpuz AS r ON r.id = d.relatorio_cpuz_id
WHERE d.sessao_id IS NULL OR d.relatorio_gerado_em IS NULL OR d.maquina_id IS NULL OR d.os_numero IS NULL OR LTRIM(RTRIM(d.os_numero)) = '';
GO

-- Remove apenas detalhes sem linha pai em relatorio_cpuz (inconsistência rara)
DELETE d FROM dbo.relatorio_cpuz_detalhe AS d
WHERE NOT EXISTS (SELECT 1 FROM dbo.relatorio_cpuz AS r WHERE r.id = d.relatorio_cpuz_id);
GO

IF EXISTS (
    SELECT 1 FROM dbo.relatorio_cpuz_detalhe
    WHERE sessao_id IS NULL OR relatorio_gerado_em IS NULL OR maquina_id IS NULL OR os_numero IS NULL
)
BEGIN
    RAISERROR(N'Migração incompleta: ainda há relatorio_cpuz_detalhe sem sessao_id/maquina_id/relatorio_gerado_em/os_numero. Verifique integridade com relatorio_cpuz.', 16, 1);
    RETURN;
END
GO

ALTER TABLE dbo.relatorio_cpuz_detalhe ALTER COLUMN sessao_id BIGINT NOT NULL;
ALTER TABLE dbo.relatorio_cpuz_detalhe ALTER COLUMN maquina_id INT NOT NULL;
ALTER TABLE dbo.relatorio_cpuz_detalhe ALTER COLUMN relatorio_gerado_em DATETIME2(0) NOT NULL;
ALTER TABLE dbo.relatorio_cpuz_detalhe ALTER COLUMN os_numero NVARCHAR(32) NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_rcpud_sess')
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD CONSTRAINT FK_rcpud_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_rcpud_os')
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD CONSTRAINT FK_rcpud_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero);
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_rcpud_maq')
    ALTER TABLE dbo.relatorio_cpuz_detalhe ADD CONSTRAINT FK_rcpud_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rcpud_os_gerado' AND object_id = OBJECT_ID(N'dbo.relatorio_cpuz_detalhe'))
    CREATE INDEX IX_rcpud_os_gerado ON dbo.relatorio_cpuz_detalhe(os_numero, relatorio_gerado_em DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_rcpud_sess' AND object_id = OBJECT_ID(N'dbo.relatorio_cpuz_detalhe'))
    CREATE INDEX IX_rcpud_sess ON dbo.relatorio_cpuz_detalhe(sessao_id);
GO
