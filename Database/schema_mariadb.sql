-- ============================================================================
-- Schema Compuword — MySQL 5.7+ / MariaDB 10.2+
-- Diagrama: DIAGRAMA_DECISAO_ER.mmd
-- Charset: utf8mb4 para texto completo (relatórios CPU-Z)
-- ============================================================================

SET NAMES utf8mb4;
SET FOREIGN_KEY_CHECKS = 0;

DROP TABLE IF EXISTS relatorio_cpuz;
DROP TABLE IF EXISTS relatorio_hwmonitor;
DROP TABLE IF EXISTS relatorio_memoria;
DROP TABLE IF EXISTS relatorio_hardware;
DROP TABLE IF EXISTS sessao_instalacao;
DROP TABLE IF EXISTS maquina_produto_inventario;
DROP TABLE IF EXISTS interacao;
DROP TABLE IF EXISTS sessao_execucao;
DROP TABLE IF EXISTS os_maquina;
DROP TABLE IF EXISTS ordem_servico;
DROP TABLE IF EXISTS maquina;
DROP TABLE IF EXISTS produto_software;
DROP TABLE IF EXISTS cliente;

SET FOREIGN_KEY_CHECKS = 1;

CREATE TABLE cliente (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    nome VARCHAR(255) NOT NULL,
    documento VARCHAR(32) NULL COMMENT 'CPF/CNPJ opcional',
    email VARCHAR(255) NULL,
    telefone VARCHAR(64) NULL,
    observacoes TEXT NULL,
    criado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    atualizado_em DATETIME NULL ON UPDATE CURRENT_TIMESTAMP
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE maquina (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    installation_id VARCHAR(255) NOT NULL COMMENT 'Fingerprint atual do app',
    machine_guid VARCHAR(64) NULL,
    bios_serial VARCHAR(128) NULL,
    chassis_serial VARCHAR(128) NULL,
    primeiro_contato_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    ultimo_contato_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP ON UPDATE CURRENT_TIMESTAMP,
    UNIQUE KEY uk_maquina_installation_id (installation_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE ordem_servico (
    os_numero VARCHAR(32) NOT NULL PRIMARY KEY,
    cliente_id INT NOT NULL,
    status VARCHAR(32) NOT NULL DEFAULT 'aberta' COMMENT 'aberta|fechada',
    descricao VARCHAR(512) NULL,
    aberto_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    fechado_em DATETIME NULL,
    CONSTRAINT fk_os_cliente FOREIGN KEY (cliente_id) REFERENCES cliente(id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE os_maquina (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    os_numero VARCHAR(32) NOT NULL,
    maquina_id INT NOT NULL,
    data_vinculo DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    ativo TINYINT(1) NOT NULL DEFAULT 1 COMMENT '1=vigente',
    CONSTRAINT fk_osm_os FOREIGN KEY (os_numero) REFERENCES ordem_servico(os_numero),
    CONSTRAINT fk_osm_maq FOREIGN KEY (maquina_id) REFERENCES maquina(id),
    KEY idx_os_maq_os (os_numero),
    KEY idx_os_maq_maq (maquina_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE sessao_execucao (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    os_numero VARCHAR(32) NOT NULL,
    maquina_id INT NOT NULL,
    iniciado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    finalizado_em DATETIME NULL,
    versao_app VARCHAR(32) NULL,
    CONSTRAINT fk_sess_os FOREIGN KEY (os_numero) REFERENCES ordem_servico(os_numero),
    CONSTRAINT fk_sess_maq FOREIGN KEY (maquina_id) REFERENCES maquina(id),
    KEY idx_sess_os_tempo (os_numero, iniciado_em),
    KEY idx_sess_maq_tempo (maquina_id, iniciado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE interacao (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    sessao_id BIGINT NOT NULL,
    tipo_evento VARCHAR(64) NOT NULL,
    status VARCHAR(32) NOT NULL,
    mensagem VARCHAR(1024) NULL,
    criado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_int_sess FOREIGN KEY (sessao_id) REFERENCES sessao_execucao(id),
    KEY idx_int_sess (sessao_id, criado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE produto_software (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    codigo VARCHAR(64) NOT NULL UNIQUE COMMENT 'winrar, chrome, ...',
    nome_exibicao VARCHAR(255) NOT NULL
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE maquina_produto_inventario (
    id INT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    maquina_id INT NOT NULL,
    produto_id INT NOT NULL,
    versao_detetada VARCHAR(128) NULL,
    detetado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    fonte VARCHAR(64) NOT NULL DEFAULT 'varredura' COMMENT 'registry|varredura|manual',
    CONSTRAINT fk_mpi_maq FOREIGN KEY (maquina_id) REFERENCES maquina(id),
    CONSTRAINT fk_mpi_prod FOREIGN KEY (produto_id) REFERENCES produto_software(id),
    UNIQUE KEY uk_maq_prod (maquina_id, produto_id),
    KEY idx_mpi_maq (maquina_id)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE sessao_instalacao (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    sessao_id BIGINT NOT NULL,
    produto_id INT NOT NULL,
    sucesso TINYINT(1) NOT NULL,
    faltava_antes TINYINT(1) NOT NULL DEFAULT 1 COMMENT '1=faltava antes desta sessao',
    exit_code INT NULL,
    executado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_sins_sess FOREIGN KEY (sessao_id) REFERENCES sessao_execucao(id),
    CONSTRAINT fk_sins_prod FOREIGN KEY (produto_id) REFERENCES produto_software(id),
    KEY idx_sins_sess (sessao_id, executado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE relatorio_hardware (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    sessao_id BIGINT NOT NULL,
    os_numero VARCHAR(32) NOT NULL,
    maquina_id INT NOT NULL,
    processador VARCHAR(512) NULL,
    ram_gb INT NULL,
    disco_gb INT NULL,
    gpu VARCHAR(512) NULL,
    sistema_operacional VARCHAR(255) NULL,
    arquitetura VARCHAR(32) NULL,
    placa_mae VARCHAR(512) NULL,
    coletado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_rhw_sess FOREIGN KEY (sessao_id) REFERENCES sessao_execucao(id),
    KEY idx_rhw_os_maq (os_numero, maquina_id, coletado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE relatorio_cpuz (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    sessao_id BIGINT NOT NULL,
    os_numero VARCHAR(32) NOT NULL,
    maquina_id INT NOT NULL,
    caminho_arquivo VARCHAR(1024) NULL,
    sha256 CHAR(64) NULL,
    tamanho_bytes BIGINT NULL,
    conteudo_texto LONGTEXT NULL,
    gerado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_rcpu_sess FOREIGN KEY (sessao_id) REFERENCES sessao_execucao(id),
    KEY idx_rcpu_os_maq (os_numero, maquina_id, gerado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE relatorio_memoria (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    sessao_id BIGINT NOT NULL,
    os_numero VARCHAR(32) NOT NULL,
    maquina_id INT NOT NULL,
    slots_json LONGTEXT NOT NULL,
    slots_total INT NOT NULL DEFAULT 0,
    coletado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_rmem_sess FOREIGN KEY (sessao_id) REFERENCES sessao_execucao(id),
    KEY idx_rmem_os_maq (os_numero, maquina_id, coletado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;

CREATE TABLE relatorio_hwmonitor (
    id BIGINT NOT NULL AUTO_INCREMENT PRIMARY KEY,
    sessao_id BIGINT NOT NULL,
    os_numero VARCHAR(32) NOT NULL,
    maquina_id INT NOT NULL,
    caminho_arquivo VARCHAR(1024) NULL,
    sha256 CHAR(64) NULL,
    tamanho_bytes BIGINT NULL,
    conteudo_texto LONGTEXT NULL,
    destaques_texto LONGTEXT NULL,
    coletado_em DATETIME NOT NULL DEFAULT CURRENT_TIMESTAMP,
    CONSTRAINT fk_rhwm_sess FOREIGN KEY (sessao_id) REFERENCES sessao_execucao(id),
    KEY idx_rhwm_os_maq (os_numero, maquina_id, coletado_em)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_unicode_ci;
