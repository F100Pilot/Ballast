using DiskDoctor.Domain.SystemItems;

namespace DiskDoctor.Domain.Tests.SystemItems;

public sealed class ProbeParsersTests
{
    private const long MB = 1024L * 1024;
    private const long GB = 1024L * MB;

    private const string VssEnglish = """
        vssadmin 1.1 - Volume Shadow Copy Service administrative command-line tool
        (C) Copyright 2001-2013 Microsoft Corp.

        Shadow Copy Storage association
           For volume: (C:)\\?\Volume{6d1f8a2c-0000-0000-0000-100000000000}\
           Shadow Copy Storage volume: (C:)\\?\Volume{6d1f8a2c-0000-0000-0000-100000000000}\
           Used Shadow Copy Storage space: 4.12 GB (2%)
           Allocated Shadow Copy Storage space: 4.53 GB (2%)
           Maximum Shadow Copy Storage space: 23.6 GB (10%)

        Shadow Copy Storage association
           For volume: (D:)\\?\Volume{11111111-0000-0000-0000-100000000000}\
           Shadow Copy Storage volume: (D:)\\?\Volume{11111111-0000-0000-0000-100000000000}\
           Used Shadow Copy Storage space: 0 bytes (0%)
           Allocated Shadow Copy Storage space: 0 bytes (0%)
           Maximum Shadow Copy Storage space: UNBOUNDED (100%)
        """;

    // Portuguese Windows: same structure, translated labels and decimal comma.
    private const string VssPortuguese = """
        vssadmin 1.1 - Ferramenta da linha de comandos administrativa do Serviço de Cópia Sombra de Volumes
        (C) Copyright 2001-2013 Microsoft Corp.

        Associação de armazenamento de cópia sombra
           Para o volume: (C:)\\?\Volume{6d1f8a2c-0000-0000-0000-100000000000}\
           Volume de armazenamento de cópia sombra: (C:)\\?\Volume{6d1f8a2c-0000-0000-0000-100000000000}\
           Espaço de armazenamento de cópia sombra utilizado: 4,12 GB (2%)
           Espaço de armazenamento de cópia sombra alocado: 4,53 GB (2%)
           Espaço máximo de armazenamento de cópia sombra: 23,6 GB (10%)
        """;

    private const string DismEnglish = """
        Deployment Image Servicing and Management tool
        Version: 10.0.26100.1

        Image Version: 10.0.26100.2454

        [===========================100.0%==========================]

        Component Store (WinSxS) information:

        Windows Explorer Reported Size of Component Store : 8.20 GB

        Actual Size of Component Store : 7.95 GB

            Shared with Windows : 5.61 GB
            Backups and Disabled Features : 2.14 GB
            Cache and Temporary Data :  192.94 MB

        Date of Last Cleanup : 2026-11-01 10:20:11

        Number of Reclaimable Packages : 3
        Component Store Cleanup Recommended : Yes

        The operation completed successfully.
        """;

    private const string DismPortuguese = """
        Ferramenta de Gestão e Manutenção de Imagens de Implementação
        Versão: 10.0.26100.1

        Informações do Arquivo de Componentes (WinSxS):

        Tamanho do Arquivo de Componentes Comunicado pelo Explorador do Windows : 8,20 GB

        Tamanho Real do Arquivo de Componentes : 7,95 GB

            Partilhado com o Windows : 5,61 GB
            Cópias de Segurança e Funcionalidades Desativadas : 2,14 GB
            Cache e Dados Temporários :  192,94 MB

        Data da Última Limpeza : 2026-11-01 10:20:11

        Número de Pacotes Recuperáveis : 0
        Limpeza do Arquivo de Componentes Recomendada : Não

        A operação foi concluída com êxito.
        """;

    [Fact]
    [Trait("Story", "US-8.1")]
    public void Shadow_storage_english()
    {
        var list = ProbeParsers.ParseShadowStorage(VssEnglish);

        Assert.Equal(2, list.Count);
        Assert.Equal(new ShadowStorage("C:", (long)Math.Round(4.12 * GB), (long)Math.Round(4.53 * GB), (long)Math.Round(23.6 * GB)), list[0]);
        Assert.Equal("D:", list[1].Volume);
        Assert.Equal(0, list[1].UsedBytes);
        Assert.Null(list[1].MaximumBytes); // unbounded
    }

    [Fact]
    [Trait("Story", "US-8.1")]
    public void Shadow_storage_portuguese_with_decimal_comma()
    {
        var c = Assert.Single(ProbeParsers.ParseShadowStorage(VssPortuguese));

        Assert.Equal("C:", c.Volume);
        Assert.Equal((long)Math.Round(4.12 * GB), c.UsedBytes);
        Assert.Equal((long)Math.Round(23.6 * GB), c.MaximumBytes);
    }

    [Theory]
    [InlineData(DismEnglish, 3, true)]
    [InlineData(DismPortuguese, 0, false)]
    [Trait("Story", "US-8.1")]
    public void Component_store_in_both_languages(string text, int packages, bool recommended)
    {
        var store = ProbeParsers.ParseComponentStore(text)!;

        Assert.NotNull(store);
        Assert.Equal((long)Math.Round(7.95 * GB), store.ActualBytes);
        Assert.Equal((long)Math.Round(2.14 * GB), store.BackupsAndDisabledBytes);
        Assert.Equal((long)Math.Round(192.94 * MB), store.CacheAndTemporaryBytes);
        Assert.Equal(store.BackupsAndDisabledBytes + store.CacheAndTemporaryBytes, store.ReclaimableBytes);
        Assert.Equal(packages, store.ReclaimablePackages);
        Assert.Equal(recommended, store.CleanupRecommended);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Error: 740\n\nElevated permissions are required to run DISM.")]
    [InlineData("garbage : x\nmore : 1 GB")]
    [Trait("Story", "US-8.1")]
    public void Unrecognised_output_yields_nothing_so_the_raw_text_is_shown(string? text)
    {
        Assert.Null(ProbeParsers.ParseComponentStore(text));
        Assert.Empty(ProbeParsers.ParseShadowStorage(text));
    }

    [Theory]
    [InlineData("4.12 GB (2%)", 4.12 * 1024 * 1024 * 1024)]
    [InlineData("1 024 KB", 1024.0 * 1024)]
    [InlineData("0 bytes (0%)", 0)]
    [InlineData("12 TB", 12.0 * 1024 * 1024 * 1024 * 1024)]
    public void Sizes(string text, double expected) => Assert.Equal((long)Math.Round(expected), ProbeParsers.ParseSize(text));

    [Theory]
    [InlineData("UNBOUNDED (100%)")]
    [InlineData("1.2.3 GB")]
    [InlineData("12 parsecs")]
    [InlineData(null)]
    public void Not_sizes(string? text) => Assert.Null(ProbeParsers.ParseSize(text));
}
