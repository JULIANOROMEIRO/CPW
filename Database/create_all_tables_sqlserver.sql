-- ============================================================================
-- Compuword (CPW) — SQL Server — Script ÚNICO (criar todas as tabelas)
-- Compatível: SQL Server 2008/2012+
--
-- Observação:
-- - Por padrão este script é "create-only" (não apaga nada).
-- - Se você quiser recriar do zero, descomente o bloco "DROP ALL" abaixo.
-- ============================================================================

SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

/* ============================
   DROP ALL (OPCIONAL)
   ============================

IF OBJECT_ID('dbo.relatorio_hwmonitor', 'U') IS NOT NULL DROP TABLE dbo.relatorio_hwmonitor;
IF OBJECT_ID('dbo.relatorio_memoria', 'U') IS NOT NULL DROP TABLE dbo.relatorio_memoria;
IF OBJECT_ID('dbo.os_processo_status', 'U') IS NOT NULL DROP TABLE dbo.os_processo_status;
IF OBJECT_ID('dbo.processo_sistema', 'U') IS NOT NULL DROP TABLE dbo.processo_sistema;
IF OBJECT_ID('dbo.relatorio_cpuz_detalhe', 'U') IS NOT NULL DROP TABLE dbo.relatorio_cpuz_detalhe;
IF OBJECT_ID('dbo.relatorio_cpuz', 'U') IS NOT NULL DROP TABLE dbo.relatorio_cpuz;
IF OBJECT_ID('dbo.relatorio_hardware', 'U') IS NOT NULL DROP TABLE dbo.relatorio_hardware;
IF OBJECT_ID('dbo.sessao_instalacao', 'U') IS NOT NULL DROP TABLE dbo.sessao_instalacao;
IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NOT NULL DROP TABLE dbo.os_produto_requerido;
IF OBJECT_ID('dbo.maquina_produto_inventario', 'U') IS NOT NULL DROP TABLE dbo.maquina_produto_inventario;
IF OBJECT_ID('dbo.interacao', 'U') IS NOT NULL DROP TABLE dbo.interacao;
IF OBJECT_ID('dbo.sessao_execucao', 'U') IS NOT NULL DROP TABLE dbo.sessao_execucao;
IF OBJECT_ID('dbo.os_maquina', 'U') IS NOT NULL DROP TABLE dbo.os_maquina;
IF OBJECT_ID('dbo.ordem_servico', 'U') IS NOT NULL DROP TABLE dbo.ordem_servico;
IF OBJECT_ID('dbo.maquina', 'U') IS NOT NULL DROP TABLE dbo.maquina;
IF OBJECT_ID('dbo.os_produto_requerido', 'U') IS NOT NULL DROP TABLE dbo.os_produto_requerido;
IF OBJECT_ID('dbo.produto_software', 'U') IS NOT NULL DROP TABLE dbo.produto_software;
IF OBJECT_ID('dbo.cliente', 'U') IS NOT NULL DROP TABLE dbo.cliente;
GO

*/

/* ============================
   BASE (cadastros)
   ============================ */

IF OBJECT_ID('dbo.cliente', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.cliente (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        nome NVARCHAR(255) NOT NULL,
        documento NVARCHAR(32) NULL,
        email NVARCHAR(255) NULL,
        telefone NVARCHAR(64) NULL,
        observacoes NVARCHAR(MAX) NULL,
        os_numero NVARCHAR(32) NULL,
        criado_em DATETIME2(0) NOT NULL CONSTRAINT DF_cliente_criado DEFAULT (SYSUTCDATETIME()),
        atualizado_em DATETIME2(0) NULL,
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_cliente_persistido DEFAULT (SYSUTCDATETIME())
    );
END
GO

IF OBJECT_ID('dbo.maquina', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.maquina (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        installation_id NVARCHAR(255) NOT NULL,
        machine_guid NVARCHAR(64) NULL,
        bios_serial NVARCHAR(128) NULL,
        chassis_serial NVARCHAR(128) NULL,
        os_numero NVARCHAR(32) NULL,
        primeiro_contato_em DATETIME2(0) NOT NULL CONSTRAINT DF_maq_primeiro DEFAULT (SYSUTCDATETIME()),
        ultimo_contato_em DATETIME2(0) NOT NULL CONSTRAINT DF_maq_ultimo DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_maq_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UK_maquina_installation_id UNIQUE (installation_id)
    );
END
GO

IF OBJECT_ID('dbo.ordem_servico', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.ordem_servico (
        os_numero NVARCHAR(32) NOT NULL PRIMARY KEY,
        cliente_id INT NOT NULL,
        status NVARCHAR(32) NOT NULL CONSTRAINT DF_os_status DEFAULT (N'aberta'),
        descricao NVARCHAR(512) NULL,
        aberto_em DATETIME2(0) NOT NULL CONSTRAINT DF_os_aberto DEFAULT (SYSUTCDATETIME()),
        fechado_em DATETIME2(0) NULL,
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_os_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_os_cliente FOREIGN KEY (cliente_id) REFERENCES dbo.cliente(id)
    );
END
GO

IF OBJECT_ID('dbo.produto_software', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.produto_software (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        codigo NVARCHAR(64) NOT NULL,
        nome_exibicao NVARCHAR(255) NOT NULL,
        os_numero NVARCHAR(32) NULL,
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_prod_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UK_produto_codigo UNIQUE (codigo)
    );
END
GO

/* ============================
   Vínculos e sessões
   ============================ */

IF OBJECT_ID('dbo.os_maquina', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.os_maquina (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        data_vinculo DATETIME2(0) NOT NULL CONSTRAINT DF_osm_vinculo DEFAULT (SYSUTCDATETIME()),
        ativo BIT NOT NULL CONSTRAINT DF_osm_ativo DEFAULT (1),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_osm_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_osm_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_osm_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id)
    );
    CREATE INDEX IX_os_maquina_os ON dbo.os_maquina(os_numero);
    CREATE INDEX IX_os_maquina_maq ON dbo.os_maquina(maquina_id);
END
GO

IF OBJECT_ID('dbo.sessao_execucao', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.sessao_execucao (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        iniciado_em DATETIME2(0) NOT NULL CONSTRAINT DF_sess_inicio DEFAULT (SYSUTCDATETIME()),
        finalizado_em DATETIME2(0) NULL,
        versao_app NVARCHAR(32) NULL,
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_sess_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_sess_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_sess_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id)
    );
    CREATE INDEX IX_sess_os_tempo ON dbo.sessao_execucao(os_numero, iniciado_em);
    CREATE INDEX IX_sess_maq_tempo ON dbo.sessao_execucao(maquina_id, iniciado_em);
END
GO

IF OBJECT_ID('dbo.interacao', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.interacao (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        sessao_id BIGINT NOT NULL,
        os_numero NVARCHAR(32) NOT NULL,
        tipo_evento NVARCHAR(64) NOT NULL,
        status NVARCHAR(32) NOT NULL,
        mensagem NVARCHAR(1024) NULL,
        criado_em DATETIME2(0) NOT NULL CONSTRAINT DF_int_criado DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_int_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_int_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id),
        CONSTRAINT FK_int_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero)
    );
    CREATE INDEX IX_interacao_sess ON dbo.interacao(sessao_id, criado_em);
    CREATE INDEX IX_interacao_os ON dbo.interacao(os_numero, criado_em);
END
GO

/* ============================
   Inventário e plano de instalação
   ============================ */

IF OBJECT_ID('dbo.maquina_produto_inventario', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.maquina_produto_inventario (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        maquina_id INT NOT NULL,
        produto_id INT NOT NULL,
        os_numero NVARCHAR(32) NULL,
        versao_detetada NVARCHAR(128) NULL,
        detetado_em DATETIME2(0) NOT NULL CONSTRAINT DF_mpi_det DEFAULT (SYSUTCDATETIME()),
        fonte NVARCHAR(64) NOT NULL CONSTRAINT DF_mpi_fonte DEFAULT (N'varredura'),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_mpi_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_mpi_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id),
        CONSTRAINT FK_mpi_prod FOREIGN KEY (produto_id) REFERENCES dbo.produto_software(id),
        CONSTRAINT UK_maq_prod UNIQUE (maquina_id, produto_id)
    );
    CREATE INDEX IX_mpi_maq ON dbo.maquina_produto_inventario(maquina_id);
    CREATE INDEX IX_mpi_os ON dbo.maquina_produto_inventario(os_numero);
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
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_ospr_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_ospr_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_ospr_prod FOREIGN KEY (produto_id) REFERENCES dbo.produto_software(id),
        CONSTRAINT UK_os_produto_requerido UNIQUE (os_numero, produto_id)
    );
    CREATE INDEX IX_os_prod_req_os ON dbo.os_produto_requerido(os_numero);
    CREATE INDEX IX_os_prod_req_prod ON dbo.os_produto_requerido(produto_id);
END
GO

IF OBJECT_ID('dbo.sessao_instalacao', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.sessao_instalacao (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        sessao_id BIGINT NOT NULL,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        produto_id INT NOT NULL,
        sucesso BIT NOT NULL,
        faltava_antes BIT NOT NULL CONSTRAINT DF_sins_faltava DEFAULT (1),
        exit_code INT NULL,
        executado_em DATETIME2(0) NOT NULL CONSTRAINT DF_sins_exec DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_sins_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_sins_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id),
        CONSTRAINT FK_sins_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_sins_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id),
        CONSTRAINT FK_sins_prod FOREIGN KEY (produto_id) REFERENCES dbo.produto_software(id)
    );
    CREATE INDEX IX_sins_sess ON dbo.sessao_instalacao(sessao_id, executado_em);
    CREATE INDEX IX_sins_os ON dbo.sessao_instalacao(os_numero, executado_em);
END
GO

/* ============================
   Relatórios (hardware, CPU-Z, memória, HWMonitor)
   ============================ */

IF OBJECT_ID('dbo.relatorio_hardware', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.relatorio_hardware (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        sessao_id BIGINT NOT NULL,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        processador NVARCHAR(512) NULL,
        ram_gb INT NULL,
        disco_gb INT NULL,
        gpu NVARCHAR(512) NULL,
        sistema_operacional NVARCHAR(255) NULL,
        arquitetura NVARCHAR(32) NULL,
        placa_mae NVARCHAR(512) NULL,
        coletado_em DATETIME2(0) NOT NULL CONSTRAINT DF_rhw_col DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_rhw_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_rhw_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id)
    );
    CREATE INDEX IX_rhw_os_maq ON dbo.relatorio_hardware(os_numero, maquina_id, coletado_em);
END
GO

IF OBJECT_ID('dbo.relatorio_cpuz', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.relatorio_cpuz (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        sessao_id BIGINT NOT NULL,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        caminho_arquivo NVARCHAR(1024) NULL,
        sha256 CHAR(64) NULL,
        tamanho_bytes BIGINT NULL,
        conteudo_texto NVARCHAR(MAX) NULL,
        gerado_em DATETIME2(0) NOT NULL CONSTRAINT DF_rcpu_gerado DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_rcpu_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_rcpu_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id)
    );
    CREATE INDEX IX_rcpu_os_maq ON dbo.relatorio_cpuz(os_numero, maquina_id, gerado_em);
END
GO

IF OBJECT_ID('dbo.relatorio_cpuz_detalhe', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.relatorio_cpuz_detalhe (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        relatorio_cpuz_id BIGINT NOT NULL,
        sessao_id BIGINT NOT NULL,
        maquina_id INT NOT NULL,
        relatorio_gerado_em DATETIME2(0) NOT NULL,
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_rcpud_persistido DEFAULT (SYSUTCDATETIME()),
        os_numero NVARCHAR(32) NOT NULL,
        data_hora NVARCHAR(64) NULL,
        cpuz_versao NVARCHAR(32) NULL,

        cpu_nome NVARCHAR(512) NULL,
        cpu_fabricante NVARCHAR(255) NULL,
        cpu_nucleos INT NULL,
        cpu_threads INT NULL,
        cpu_velocidade_mhz INT NULL,
        cpu_tdp_watts DECIMAL(10,3) NULL,
        cpu_socket NVARCHAR(128) NULL,
        cpu_arquitetura NVARCHAR(32) NULL,

        memoria_total_gb INT NULL,
        memoria_modulos_instalados INT NULL,
        memoria_modulos_json NVARCHAR(MAX) NULL,
        memoria_tipo NVARCHAR(64) NULL,
        memoria_canais NVARCHAR(64) NULL,
        memoria_frequencia NVARCHAR(64) NULL,

        placa_mae_fabricante NVARCHAR(255) NULL,
        placa_mae_modelo NVARCHAR(255) NULL,
        placa_mae_serial NVARCHAR(255) NULL,
        bios_versao NVARCHAR(255) NULL,
        bios_data NVARCHAR(64) NULL,

        gpus_json NVARCHAR(MAX) NULL,
        gpu_nome NVARCHAR(512) NULL,
        gpu_fabricante NVARCHAR(255) NULL,
        gpu_memoria NVARCHAR(64) NULL,
        gpu_driver NVARCHAR(64) NULL,

        discos_json NVARCHAR(MAX) NULL,
        disco_nome NVARCHAR(512) NULL,
        disco_capacidade NVARCHAR(64) NULL,
        disco_tipo NVARCHAR(64) NULL,

        so_nome NVARCHAR(255) NULL,
        so_arquitetura NVARCHAR(32) NULL,
        so_maquina NVARCHAR(255) NULL,

        temp_cpu_package_c DECIMAL(10,3) NULL,
        temp_cpu_max_c DECIMAL(10,3) NULL,
        temp_cpu_core0_c DECIMAL(10,3) NULL,
        temp_cpu_core1_c DECIMAL(10,3) NULL,

        CONSTRAINT FK_rcpud_rel FOREIGN KEY (relatorio_cpuz_id) REFERENCES dbo.relatorio_cpuz(id),
        CONSTRAINT FK_rcpud_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id),
        CONSTRAINT FK_rcpud_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_rcpud_maq FOREIGN KEY (maquina_id) REFERENCES dbo.maquina(id),
        CONSTRAINT UK_rcpud_rel UNIQUE (relatorio_cpuz_id)
    );
    CREATE INDEX IX_rcpud_rel ON dbo.relatorio_cpuz_detalhe(relatorio_cpuz_id);
    CREATE INDEX IX_rcpud_os_gerado ON dbo.relatorio_cpuz_detalhe(os_numero, relatorio_gerado_em DESC);
    CREATE INDEX IX_rcpud_sess ON dbo.relatorio_cpuz_detalhe(sessao_id);
END
GO

IF OBJECT_ID('dbo.relatorio_memoria', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.relatorio_memoria (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        sessao_id BIGINT NOT NULL,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        slots_json NVARCHAR(MAX) NOT NULL,
        slots_total INT NOT NULL CONSTRAINT DF_rmem_total DEFAULT (0),
        coletado_em DATETIME2(0) NOT NULL CONSTRAINT DF_rmem_col DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_rmem_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_rmem_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id)
    );
    CREATE INDEX IX_rmem_os_maq ON dbo.relatorio_memoria(os_numero, maquina_id, coletado_em);
END
GO

IF OBJECT_ID('dbo.relatorio_hwmonitor', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.relatorio_hwmonitor (
        id BIGINT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        sessao_id BIGINT NOT NULL,
        os_numero NVARCHAR(32) NOT NULL,
        maquina_id INT NOT NULL,
        caminho_arquivo NVARCHAR(1024) NULL,
        sha256 CHAR(64) NULL,
        tamanho_bytes BIGINT NULL,
        conteudo_texto NVARCHAR(MAX) NULL,
        destaques_texto NVARCHAR(MAX) NULL,
        coletado_em DATETIME2(0) NOT NULL CONSTRAINT DF_rhwm_col DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_rhwm_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_rhwm_sess FOREIGN KEY (sessao_id) REFERENCES dbo.sessao_execucao(id)
    );
    CREATE INDEX IX_rhwm_os_maq ON dbo.relatorio_hwmonitor(os_numero, maquina_id, coletado_em);
END
GO

IF OBJECT_ID('dbo.processo_sistema', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.processo_sistema (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        codigo NVARCHAR(64) NOT NULL,
        nome NVARCHAR(255) NOT NULL,
        ativo BIT NOT NULL CONSTRAINT DF_proc_ativo DEFAULT (1),
        criado_em DATETIME2(0) NOT NULL CONSTRAINT DF_proc_criado DEFAULT (SYSUTCDATETIME()),
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_proc_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT UK_processo_codigo UNIQUE (codigo)
    );
END
GO

IF OBJECT_ID('dbo.os_processo_status', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.os_processo_status (
        id INT NOT NULL IDENTITY(1,1) PRIMARY KEY,
        os_numero NVARCHAR(32) NOT NULL,
        processo_id INT NOT NULL,
        obrigatorio BIT NOT NULL CONSTRAINT DF_osproc_obrig DEFAULT (0),
        concluido_em DATETIME2(0) NULL,
        persistido_em DATETIME2(0) NOT NULL CONSTRAINT DF_osproc_persistido DEFAULT (SYSUTCDATETIME()),
        CONSTRAINT FK_osproc_os FOREIGN KEY (os_numero) REFERENCES dbo.ordem_servico(os_numero),
        CONSTRAINT FK_osproc_proc FOREIGN KEY (processo_id) REFERENCES dbo.processo_sistema(id),
        CONSTRAINT UK_os_processo UNIQUE (os_numero, processo_id)
    );
    CREATE INDEX IX_os_processo_os ON dbo.os_processo_status(os_numero);
    CREATE INDEX IX_os_processo_proc ON dbo.os_processo_status(processo_id);
END
GO

PRINT N'CPW: create_all_tables_sqlserver.sql concluído.';
GO
