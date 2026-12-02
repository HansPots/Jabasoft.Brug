using System.Diagnostics;
using Microsoft.Data.SqlClient;

namespace Jabasoft.Brug.App.Data;

/// <summary>
/// De eigen database van de Brug: JabasoftBrug op LocalDB. Wordt bij het
/// opstarten aangemaakt als hij er nog niet is, en daarna bijgewerkt met
/// de genummerde stappen hieronder (bijgehouden in dbo.Schemaversie).
///
/// Bewust zonder Entity Framework: een paar tabellen met gewone SQL is hier
/// overzichtelijker dan migraties via de tooling, die met een WinUI-project
/// lastig samenwerkt. Elke tabel krijgt CreatedAtUtc en UpdatedAtUtc, als
/// laatste kolommen, die de database zelf vult.
/// </summary>
public static class BrugDatabase
{
    public const string Naam = "JabasoftBrug";
    private const string Server = @"(localdb)\MSSQLLocalDB";

    public static string Verbinding { get; } =
        $"Server={Server};Database={Naam};Integrated Security=True;Encrypt=True;TrustServerCertificate=True;";

    private static readonly string Master =
        $"Server={Server};Database=master;Integrated Security=True;Encrypt=True;TrustServerCertificate=True;";

    /// <summary>Of de database klaar is voor gebruik; false als LocalDB niet bereikbaar was.</summary>
    public static bool Beschikbaar { get; private set; }

    /// <summary>Waarom de database niet beschikbaar is (null als hij dat wel is).</summary>
    public static string? Fout { get; private set; }

    private static readonly string[] Stappen =
    [
        // 1: modellen - waarvoor een model is en waar het goed in is.
        """
        CREATE TABLE dbo.Modellen (
            Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Modellen PRIMARY KEY,
            Naam         NVARCHAR(200)  NOT NULL CONSTRAINT UQ_Modellen_Naam UNIQUE,
            Soort        NVARCHAR(50)   NOT NULL,
            Maker        NVARCHAR(100)  NOT NULL,
            Grootte      NVARCHAR(100)  NOT NULL,
            Doel         NVARCHAR(500)  NOT NULL,
            SterkIn      NVARCHAR(1000) NOT NULL,
            MinderGoedIn NVARCHAR(1000) NOT NULL,
            Notitie      NVARCHAR(2000) NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Modellen_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Modellen_Updated DEFAULT SYSUTCDATETIME())
        """,

        // 2: sterren - zelf ingestelde kwaliteit (0-5) en eigen favoriet per onderdeel (zie Modelsterren).
        """
        CREATE TABLE dbo.Modelsterren (
            Naam         NVARCHAR(200) NOT NULL CONSTRAINT PK_Modelsterren PRIMARY KEY,
            Sterren      TINYINT NOT NULL CONSTRAINT CK_Modelsterren_Sterren CHECK (Sterren BETWEEN 0 AND 5),
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Modelsterren_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Modelsterren_Updated DEFAULT SYSUTCDATETIME());
        CREATE TABLE dbo.Favorieten (
            Naam         NVARCHAR(200) NOT NULL,
            Onderdeel    NVARCHAR(50)  NOT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Favorieten_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Favorieten_Updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_Favorieten PRIMARY KEY (Naam, Onderdeel));
        """,

        // 3: TabStudio - eigen schema; de Python-service (TabStudio.Audio) schrijft hierin. Vervangt de database
        // JabaSoftTabStudio, waaruit Modules\TabStudio\Overstap de gegevens eenmalig overzet. UpdatedAtUtc houden
        // triggers bij. Batches gescheiden door GO (een trigger moet zijn eigen batch hebben).
        """
        CREATE SCHEMA tabstudio;
        GO
        CREATE TABLE dbo.Overgezet (
            Onderdeel    NVARCHAR(50)   NOT NULL CONSTRAINT PK_Overgezet PRIMARY KEY,
            Toelichting  NVARCHAR(1000) NOT NULL CONSTRAINT DF_Overgezet_Toelichting DEFAULT '',
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Overgezet_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Overgezet_Updated DEFAULT SYSUTCDATETIME());

        CREATE TABLE tabstudio.Taken (
            JobId        NVARCHAR(100)  NOT NULL CONSTRAINT PK_Taken PRIMARY KEY,
            Titel        NVARCHAR(400)  NOT NULL CONSTRAINT DF_Taken_Titel DEFAULT '',
            Bron         NVARCHAR(800)  NOT NULL,
            Status       NVARCHAR(20)   NOT NULL CONSTRAINT DF_Taken_Status DEFAULT 'wachtend'
                         CONSTRAINT CK_Taken_Status CHECK (Status IN ('wachtend', 'bezig', 'klaar', 'mislukt')),
            Stemming     SMALLINT       NOT NULL CONSTRAINT DF_Taken_Stemming DEFAULT 0
                         CONSTRAINT CK_Taken_Stemming CHECK (Stemming IN (0, -1, -2)),
            Nagekeken    BIT            NOT NULL CONSTRAINT DF_Taken_Nagekeken DEFAULT 0,
            Foutmelding  NVARCHAR(2000) NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Taken_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Taken_Updated DEFAULT SYSUTCDATETIME());

        CREATE TABLE tabstudio.Correcties (
            Id                UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_Correcties PRIMARY KEY CONSTRAINT DF_Correcties_Id DEFAULT NEWID(),
            JobId             NVARCHAR(100) NOT NULL CONSTRAINT FK_Correcties_Taken REFERENCES tabstudio.Taken (JobId) ON DELETE CASCADE,
            Tijd              FLOAT NOT NULL,
            Midi              INT   NOT NULL,
            VoorgesteldeSnaar INT   NOT NULL,
            VoorgesteldeFret  INT   NOT NULL,
            GekozenSnaar      INT   NOT NULL,
            GekozenFret       INT   NOT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Correcties_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Correcties_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_Correcties_Opzoek ON tabstudio.Correcties (JobId, Tijd, Midi);

        CREATE TABLE tabstudio.ExtraNoten (
            Id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_ExtraNoten PRIMARY KEY CONSTRAINT DF_ExtraNoten_Id DEFAULT NEWID(),
            JobId        NVARCHAR(100) NOT NULL CONSTRAINT FK_ExtraNoten_Taken REFERENCES tabstudio.Taken (JobId) ON DELETE CASCADE,
            Tijd         FLOAT NOT NULL,
            MelodieMidi  INT   NOT NULL,
            Midi         INT   NOT NULL,
            Snaar        INT   NOT NULL,
            Fret         INT   NOT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_ExtraNoten_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_ExtraNoten_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_ExtraNoten_Opzoek ON tabstudio.ExtraNoten (JobId, Tijd, Midi);

        CREATE TABLE tabstudio.VerwijderdeNoten (
            Id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_VerwijderdeNoten PRIMARY KEY CONSTRAINT DF_VerwijderdeNoten_Id DEFAULT NEWID(),
            JobId        NVARCHAR(100) NOT NULL CONSTRAINT FK_VerwijderdeNoten_Taken REFERENCES tabstudio.Taken (JobId) ON DELETE CASCADE,
            Tijd         FLOAT NOT NULL,
            Midi         INT   NOT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_VerwijderdeNoten_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_VerwijderdeNoten_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_VerwijderdeNoten_Opzoek ON tabstudio.VerwijderdeNoten (JobId, Tijd, Midi);

        CREATE TABLE tabstudio.LeerVideos (
            VideoId         NVARCHAR(64)   NOT NULL CONSTRAINT PK_LeerVideos PRIMARY KEY,
            Bron            NVARCHAR(10)   NOT NULL CONSTRAINT DF_LeerVideos_Bron DEFAULT 'youtube'
                            CONSTRAINT CK_LeerVideos_Bron CHECK (Bron IN ('youtube', 'eigen')),
            Url             NVARCHAR(400)  NOT NULL,
            Titel           NVARCHAR(400)  NOT NULL CONSTRAINT DF_LeerVideos_Titel DEFAULT '',
            Status          NVARCHAR(20)   NOT NULL CONSTRAINT DF_LeerVideos_Status DEFAULT 'wachtrij',
            Stap            NVARCHAR(200)  NOT NULL CONSTRAINT DF_LeerVideos_Stap DEFAULT '',
            Afgekeurd       BIT            NOT NULL CONSTRAINT DF_LeerVideos_Afgekeurd DEFAULT 0,
            AantalOcrNoten  INT            NOT NULL CONSTRAINT DF_LeerVideos_Ocr DEFAULT 0,
            AantalLeerNoten INT            NOT NULL CONSTRAINT DF_LeerVideos_Leer DEFAULT 0,
            DuurS           FLOAT          NOT NULL CONSTRAINT DF_LeerVideos_Duur DEFAULT 0,
            Foutmelding     NVARCHAR(1000) NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_LeerVideos_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_LeerVideos_Updated DEFAULT SYSUTCDATETIME());

        CREATE TABLE tabstudio.LeerNoten (
            Id           UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_LeerNoten PRIMARY KEY CONSTRAINT DF_LeerNoten_Id DEFAULT NEWID(),
            VideoId      NVARCHAR(64) NOT NULL CONSTRAINT FK_LeerNoten_LeerVideos REFERENCES tabstudio.LeerVideos (VideoId) ON DELETE CASCADE,
            Tijd         FLOAT NOT NULL,
            Midi         INT   NOT NULL,
            Snaar        INT   NOT NULL,
            Fret         INT   NOT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_LeerNoten_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_LeerNoten_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_LeerNoten_Video ON tabstudio.LeerNoten (VideoId, Tijd);

        CREATE TABLE tabstudio.Meetstukken (
            VideoId      NVARCHAR(64) NOT NULL CONSTRAINT PK_Meetstukken PRIMARY KEY
                         CONSTRAINT FK_Meetstukken_LeerVideos REFERENCES tabstudio.LeerVideos (VideoId) ON DELETE CASCADE,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Meetstukken_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Meetstukken_Updated DEFAULT SYSUTCDATETIME());

        CREATE TABLE tabstudio.MeetRuns (
            Id              UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_MeetRuns PRIMARY KEY CONSTRAINT DF_MeetRuns_Id DEFAULT NEWID(),
            Label           NVARCHAR(200) NOT NULL CONSTRAINT DF_MeetRuns_Label DEFAULT '',
            AantalSongs     INT NULL,
            AantalLeerNoten INT NOT NULL CONSTRAINT DF_MeetRuns_Leer DEFAULT 0,
            AantalStukken   INT NOT NULL CONSTRAINT DF_MeetRuns_Stukken DEFAULT 0,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_MeetRuns_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_MeetRuns_Updated DEFAULT SYSUTCDATETIME());

        CREATE TABLE tabstudio.MeetResultaten (
            Id            UNIQUEIDENTIFIER NOT NULL CONSTRAINT PK_MeetResultaten PRIMARY KEY CONSTRAINT DF_MeetResultaten_Id DEFAULT NEWID(),
            RunId         UNIQUEIDENTIFIER NOT NULL CONSTRAINT FK_MeetResultaten_MeetRuns REFERENCES tabstudio.MeetRuns (Id) ON DELETE CASCADE,
            Methode       NVARCHAR(50)  NOT NULL,
            StukId        NVARCHAR(64)  NOT NULL,
            StukNaam      NVARCHAR(400) NOT NULL CONSTRAINT DF_MeetResultaten_Naam DEFAULT '',
            Bron          NVARCHAR(20)  NOT NULL,
            AantalNoten   INT   NOT NULL CONSTRAINT DF_MeetResultaten_Noten DEFAULT 0,
            PitchRecall   FLOAT NOT NULL CONSTRAINT DF_MeetResultaten_PR DEFAULT 0,
            PitchPrecisie FLOAT NOT NULL CONSTRAINT DF_MeetResultaten_PP DEFAULT 0,
            TabRecall     FLOAT NOT NULL CONSTRAINT DF_MeetResultaten_TR DEFAULT 0,
            TabPrecisie   FLOAT NOT NULL CONSTRAINT DF_MeetResultaten_TP DEFAULT 0,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_MeetResultaten_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_MeetResultaten_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_MeetResultaten_Run ON tabstudio.MeetResultaten (RunId, Methode);
        GO
        """ + "\n" + string.Join("\nGO\n", new (string Tabel, string Sleutel)[]
        {
            ("Taken", "JobId"), ("Correcties", "Id"), ("ExtraNoten", "Id"), ("VerwijderdeNoten", "Id"),
            ("LeerVideos", "VideoId"), ("LeerNoten", "Id"), ("Meetstukken", "VideoId"), ("MeetRuns", "Id"), ("MeetResultaten", "Id"),
        }.Select(t => $"""
            CREATE TRIGGER tabstudio.TR_{t.Tabel}_UpdatedAtUtc ON tabstudio.{t.Tabel} AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF UPDATE(UpdatedAtUtc) RETURN;
                UPDATE d SET UpdatedAtUtc = SYSUTCDATETIME() FROM tabstudio.{t.Tabel} d JOIN inserted i ON i.{t.Sleutel} = d.{t.Sleutel};
            END
            """)),

        // 4: AI Studio - bewaarde gesprekken (Assistent, Afbeelding, Chat). Een beurt bewaart wat er op het scherm
        // stond (Tekst) en, als dat anders was, wat er naar het model ging (ModelTekst: met beeldbeschrijving of HTML).
        // Een melding (fout, toegepast voorstel) staat wel op het scherm maar gaat niet naar het model.
        """
        CREATE SCHEMA aistudio;
        GO
        CREATE TABLE aistudio.Gesprekken (
            Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Gesprekken PRIMARY KEY,
            Soort        NVARCHAR(20)   NOT NULL CONSTRAINT CK_Gesprekken_Soort CHECK (Soort IN ('project', 'afbeelding', 'chat')),
            Titel        NVARCHAR(200)  NOT NULL CONSTRAINT DF_Gesprekken_Titel DEFAULT '',
            Project      NVARCHAR(1000) NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Gesprekken_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Gesprekken_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_Gesprekken_Soort ON aistudio.Gesprekken (Soort, Project);

        CREATE TABLE aistudio.Beurten (
            Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Beurten PRIMARY KEY,
            GesprekId    INT NOT NULL CONSTRAINT FK_Beurten_Gesprekken REFERENCES aistudio.Gesprekken (Id) ON DELETE CASCADE,
            Volgnummer   INT NOT NULL,
            Rol          NVARCHAR(20)  NOT NULL CONSTRAINT CK_Beurten_Rol CHECK (Rol IN ('user', 'assistant', 'melding')),
            Tekst        NVARCHAR(MAX) NOT NULL,
            ModelTekst   NVARCHAR(MAX) NULL,
            Model        NVARCHAR(200) NULL,
            Tokens       INT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Beurten_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Beurten_Updated DEFAULT SYSUTCDATETIME());
        CREATE UNIQUE INDEX UX_Beurten_Volgorde ON aistudio.Beurten (GesprekId, Volgnummer);
        GO
        """ + "\n" + Triggers("aistudio", ("Gesprekken", "Id"), ("Beurten", "Id")),

        // 5: AI Studio - de zoek-meetlat. Een meetvraag is een vraag met de bestanden die er echt bij horen (relatief
        // aan de projectmap, één per regel); Nagekeken zet de gebruiker als hij de vraag heeft goedgekeurd. Een
        // meetronde bewaart de uitslag van één meting, met het embeddingmodel erbij, zodat je ziet of iets beter werd.
        """
        CREATE TABLE aistudio.Meetvragen (
            Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Meetvragen PRIMARY KEY,
            Project      NVARCHAR(1000) NOT NULL,
            Vraag        NVARCHAR(1000) NOT NULL,
            Bestanden    NVARCHAR(MAX)  NOT NULL,
            Nagekeken    BIT            NOT NULL CONSTRAINT DF_Meetvragen_Nagekeken DEFAULT 0,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Meetvragen_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Meetvragen_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_Meetvragen_Project ON aistudio.Meetvragen (Project);

        CREATE TABLE aistudio.Meetrondes (
            Id              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Meetrondes PRIMARY KEY,
            Project         NVARCHAR(1000) NOT NULL,
            Embeddingmodel  NVARCHAR(200)  NOT NULL,
            Vragen          INT            NOT NULL,
            Nagekeken       INT            NOT NULL,
            EersteRonde     FLOAT          NOT NULL,
            Context         FLOAT          NOT NULL,
            Top10           FLOAT          NOT NULL,
            Mrr             FLOAT          NOT NULL,
            Details         NVARCHAR(MAX)  NOT NULL,
            CreatedAtUtc    DATETIME2 NOT NULL CONSTRAINT DF_Meetrondes_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc    DATETIME2 NOT NULL CONSTRAINT DF_Meetrondes_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_Meetrondes_Project ON aistudio.Meetrondes (Project);
        GO
        """ + "\n" + Triggers("aistudio", ("Meetvragen", "Id"), ("Meetrondes", "Id")),

        // 6: ImageFunn › Content - groepen en labels bij de gemaakte beelden en video's. Pad is relatief aan de
        // uitvoermap van ImageFunn. Een item zit in hooguit één groep (rij in Indeling) en heeft nul of meer labels.
        // Zichtbaar = 0: de andere ImageFunn-schermen tonen de inhoud van die groep niet.
        """
        CREATE SCHEMA imagefunn;
        GO
        CREATE TABLE imagefunn.Groepen (
            Id           INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_Groepen PRIMARY KEY,
            Naam         NVARCHAR(100) NOT NULL CONSTRAINT UQ_Groepen_Naam UNIQUE,
            Zichtbaar    BIT NOT NULL CONSTRAINT DF_Groepen_Zichtbaar DEFAULT 1,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Groepen_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Groepen_Updated DEFAULT SYSUTCDATETIME());

        CREATE TABLE imagefunn.Indeling (
            Pad          NVARCHAR(300) NOT NULL CONSTRAINT PK_Indeling PRIMARY KEY,
            GroepId      INT NOT NULL CONSTRAINT FK_Indeling_Groepen REFERENCES imagefunn.Groepen (Id) ON DELETE CASCADE,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Indeling_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Indeling_Updated DEFAULT SYSUTCDATETIME());
        CREATE INDEX IX_Indeling_Groep ON imagefunn.Indeling (GroepId);

        CREATE TABLE imagefunn.Labels (
            Pad          NVARCHAR(300) NOT NULL,
            Label        NVARCHAR(100) NOT NULL,
            CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Labels_Created DEFAULT SYSUTCDATETIME(),
            UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Labels_Updated DEFAULT SYSUTCDATETIME(),
            CONSTRAINT PK_Labels PRIMARY KEY (Pad, Label));
        GO
        """ + "\n" + Triggers("imagefunn", ("Groepen", "Id"), ("Indeling", "Pad")),
    ];

    /// <summary>Per tabel een trigger die UpdatedAtUtc bijhoudt bij elke wijziging, als losse batches (GO ertussen).</summary>
    private static string Triggers(string schema, params (string Tabel, string Sleutel)[] tabellen) =>
        string.Join("\nGO\n", tabellen.Select(t => $"""
            CREATE TRIGGER {schema}.TR_{t.Tabel}_UpdatedAtUtc ON {schema}.{t.Tabel} AFTER UPDATE AS
            BEGIN
                SET NOCOUNT ON;
                IF UPDATE(UpdatedAtUtc) RETURN;
                UPDATE d SET UpdatedAtUtc = SYSUTCDATETIME() FROM {schema}.{t.Tabel} d JOIN inserted i ON i.{t.Sleutel} = d.{t.Sleutel};
            END
            """));

    /// <summary>Zelf ingestelde kwaliteit per model en eigen favorieten (model, onderdeel).</summary>
    public static async Task<(Dictionary<string, int> Sterren, HashSet<(string Naam, string Onderdeel)> Favorieten)> SterrenAsync()
    {
        var sterren = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var favorieten = new HashSet<(string, string)>();
        if (!Beschikbaar)
        {
            return (sterren, favorieten);
        }

        try
        {
            await using var verbinding = new SqlConnection(Verbinding);
            await verbinding.OpenAsync();

            await using (var opdracht = new SqlCommand("SELECT Naam, Sterren FROM dbo.Modelsterren", verbinding))
            await using (var lezer = await opdracht.ExecuteReaderAsync())
            {
                while (await lezer.ReadAsync())
                {
                    sterren[lezer.GetString(0)] = lezer.GetByte(1);
                }
            }

            await using (var opdracht = new SqlCommand("SELECT Naam, Onderdeel FROM dbo.Favorieten", verbinding))
            await using (var lezer = await opdracht.ExecuteReaderAsync())
            {
                while (await lezer.ReadAsync())
                {
                    favorieten.Add((lezer.GetString(0).ToLowerInvariant(), lezer.GetString(1)));
                }
            }
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("brug", $"Sterren lezen mislukt: {fout.Message}");
        }

        return (sterren, favorieten);
    }

    /// <summary>Zet de eigen kwaliteit van een model (0-5), of haalt hem weg (null = weer de schatting). Null als het lukte, anders de reden.</summary>
    public static Task<string?> ZetSterrenAsync(string naam, int? sterren) => VoerVeiligAsync(sterren is { } aantal
        ? ("""
           UPDATE dbo.Modelsterren SET Sterren = @sterren, UpdatedAtUtc = SYSUTCDATETIME() WHERE Naam = @naam;
           IF @@ROWCOUNT = 0 INSERT INTO dbo.Modelsterren (Naam, Sterren) VALUES (@naam, @sterren);
           """, [("@naam", naam), ("@sterren", Math.Clamp(aantal, 0, 5))])
        : ("DELETE FROM dbo.Modelsterren WHERE Naam = @naam", [("@naam", naam)]));

    /// <summary>Zet of haalt een eigen favoriet. Null als het lukte, anders de reden.</summary>
    public static Task<string?> ZetFavorietAsync(string naam, string onderdeel, bool favoriet) => VoerVeiligAsync(favoriet
        ? ("""
           IF NOT EXISTS (SELECT 1 FROM dbo.Favorieten WHERE Naam = @naam AND Onderdeel = @onderdeel)
               INSERT INTO dbo.Favorieten (Naam, Onderdeel) VALUES (@naam, @onderdeel);
           """, [("@naam", naam), ("@onderdeel", onderdeel)])
        : ("DELETE FROM dbo.Favorieten WHERE Naam = @naam AND Onderdeel = @onderdeel", [("@naam", naam), ("@onderdeel", onderdeel)]));

    private static async Task<string?> VoerVeiligAsync((string Sql, (string Naam, object Waarde)[] Parameters) opdrachtInfo)
    {
        if (!Beschikbaar)
        {
            return Fout ?? "Database niet beschikbaar";
        }

        try
        {
            await using var verbinding = new SqlConnection(Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand(opdrachtInfo.Sql, verbinding);
            foreach (var (naam, waarde) in opdrachtInfo.Parameters)
            {
                opdracht.Parameters.AddWithValue(naam, waarde);
            }

            await opdracht.ExecuteNonQueryAsync();
            return null;
        }
        catch (Exception fout)
        {
            return fout.Message;
        }
    }

    /// <summary>Maakt de database aan en brengt hem bij. Gooit nooit: lukt het niet, dan is <see cref="Beschikbaar"/> false.</summary>
    public static async Task VoorbereidenAsync()
    {
        try
        {
            await using (var master = new SqlConnection(Master))
            {
                await master.OpenAsync();
                await VoerAsync(master, $"IF DB_ID('{Naam}') IS NULL CREATE DATABASE [{Naam}]");
            }

            await using var verbinding = new SqlConnection(Verbinding);
            await verbinding.OpenAsync();

            await VoerAsync(verbinding, """
                IF OBJECT_ID('dbo.Schemaversie') IS NULL
                CREATE TABLE dbo.Schemaversie (
                    Versie       INT NOT NULL CONSTRAINT PK_Schemaversie PRIMARY KEY,
                    CreatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Schemaversie_Created DEFAULT SYSUTCDATETIME(),
                    UpdatedAtUtc DATETIME2 NOT NULL CONSTRAINT DF_Schemaversie_Updated DEFAULT SYSUTCDATETIME())
                """);

            await using (var lees = new SqlCommand("SELECT ISNULL(MAX(Versie), 0) FROM dbo.Schemaversie", verbinding))
            {
                var huidig = Convert.ToInt32(await lees.ExecuteScalarAsync());
                for (var stap = huidig; stap < Stappen.Length; stap++)
                {
                    // Eén stap in één transactie, zodat een halve stap niet blijft staan; GO-regels scheiden batches.
                    await using var transactie = (SqlTransaction)await verbinding.BeginTransactionAsync();
                    foreach (var batch in Batches(Stappen[stap]))
                    {
                        await using var opdracht = new SqlCommand(batch, verbinding, transactie);
                        await opdracht.ExecuteNonQueryAsync();
                    }

                    await using (var versie = new SqlCommand($"INSERT INTO dbo.Schemaversie (Versie) VALUES ({stap + 1})", verbinding, transactie))
                    {
                        await versie.ExecuteNonQueryAsync();
                    }

                    await transactie.CommitAsync();
                    App.AppLog.Schrijf("brug", $"Database {Naam}: stap {stap + 1} uitgevoerd");
                }
            }

            await VulModellenAsync(verbinding);

            Beschikbaar = true;
            Fout = null;
            App.AppLog.Schrijf("brug", $"Database {Naam} klaar");
        }
        catch (Exception fout)
        {
            Beschikbaar = false;
            Fout = fout.Message;
            App.AppLog.Schrijf("brug", $"Database {Naam} niet bereikbaar: {fout.Message}");
        }
    }

    /// <summary>Hoe lang een eenvoudige vraag aan de database duurt; voor Health.</summary>
    public static async Task<(bool Gelukt, TimeSpan Duur, string? Fout)> ControleerAsync()
    {
        var klok = Stopwatch.StartNew();
        try
        {
            await using var verbinding = new SqlConnection(Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand("SELECT COUNT(*) FROM dbo.Modellen", verbinding);
            await opdracht.ExecuteScalarAsync();
            return (true, klok.Elapsed, null);
        }
        catch (Exception fout)
        {
            return (false, klok.Elapsed, fout.Message);
        }
    }

    /// <summary>Alle modellen uit de database; zonder database de beginvulling.</summary>
    public static async Task<IReadOnlyList<Modelinfo>> ModellenAsync()
    {
        if (!Beschikbaar)
        {
            return Modelcatalogus.Beginvulling;
        }

        try
        {
            await using var verbinding = new SqlConnection(Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand(
                "SELECT Naam, Soort, Maker, Grootte, Doel, SterkIn, MinderGoedIn, Notitie FROM dbo.Modellen ORDER BY Naam",
                verbinding);
            await using var lezer = await opdracht.ExecuteReaderAsync();

            var lijst = new List<Modelinfo>();
            while (await lezer.ReadAsync())
            {
                lijst.Add(new Modelinfo(
                    lezer.GetString(0), lezer.GetString(1), lezer.GetString(2), lezer.GetString(3),
                    lezer.GetString(4), lezer.GetString(5), lezer.GetString(6),
                    lezer.IsDBNull(7) ? null : lezer.GetString(7)));
            }

            return lijst;
        }
        catch (Exception fout)
        {
            App.AppLog.Schrijf("brug", $"Modellen lezen mislukt: {fout.Message}");
            return Modelcatalogus.Beginvulling;
        }
    }

    /// <summary>Bewaart een model (nieuw of aangepast). Null als het gelukt is, anders de reden.</summary>
    public static async Task<string?> BewaarModelAsync(Modelinfo model)
    {
        if (!Beschikbaar)
        {
            return Fout ?? "Database niet beschikbaar";
        }

        try
        {
            await using var verbinding = new SqlConnection(Verbinding);
            await verbinding.OpenAsync();
            await using var opdracht = new SqlCommand("""
                UPDATE dbo.Modellen
                SET Soort = @soort, Maker = @maker, Grootte = @grootte, Doel = @doel,
                    SterkIn = @sterk, MinderGoedIn = @minder, Notitie = @notitie, UpdatedAtUtc = SYSUTCDATETIME()
                WHERE Naam = @naam;
                IF @@ROWCOUNT = 0
                    INSERT INTO dbo.Modellen (Naam, Soort, Maker, Grootte, Doel, SterkIn, MinderGoedIn, Notitie)
                    VALUES (@naam, @soort, @maker, @grootte, @doel, @sterk, @minder, @notitie);
                """, verbinding);
            VulParameters(opdracht, model);
            await opdracht.ExecuteNonQueryAsync();
            return null;
        }
        catch (Exception fout)
        {
            return fout.Message;
        }
    }

    /// <summary>Zet de beginvulling erin voor modellen die nog niet in de tabel staan.</summary>
    private static async Task VulModellenAsync(SqlConnection verbinding)
    {
        var nieuw = 0;
        foreach (var model in Modelcatalogus.Beginvulling)
        {
            await using var opdracht = new SqlCommand("""
                IF NOT EXISTS (SELECT 1 FROM dbo.Modellen WHERE Naam = @naam)
                    INSERT INTO dbo.Modellen (Naam, Soort, Maker, Grootte, Doel, SterkIn, MinderGoedIn, Notitie)
                    VALUES (@naam, @soort, @maker, @grootte, @doel, @sterk, @minder, @notitie);
                """, verbinding);
            VulParameters(opdracht, model);
            nieuw += await opdracht.ExecuteNonQueryAsync() > 0 ? 1 : 0;
        }

        if (nieuw > 0)
        {
            App.AppLog.Schrijf("brug", $"Modeltabel aangevuld met {nieuw} modellen");
        }
    }

    private static void VulParameters(SqlCommand opdracht, Modelinfo model)
    {
        opdracht.Parameters.AddWithValue("@naam", model.Naam);
        opdracht.Parameters.AddWithValue("@soort", model.Soort);
        opdracht.Parameters.AddWithValue("@maker", model.Maker);
        opdracht.Parameters.AddWithValue("@grootte", model.Grootte);
        opdracht.Parameters.AddWithValue("@doel", model.Doel);
        opdracht.Parameters.AddWithValue("@sterk", model.SterkIn);
        opdracht.Parameters.AddWithValue("@minder", model.MinderGoedIn);
        opdracht.Parameters.AddWithValue("@notitie", (object?)model.Notitie ?? DBNull.Value);
    }

    private static async Task VoerAsync(SqlConnection verbinding, string sql)
    {
        await using var opdracht = new SqlCommand(sql, verbinding);
        await opdracht.ExecuteNonQueryAsync();
    }

    /// <summary>De batches van een stap: gescheiden door regels met alleen GO, zoals in een SQL-script.</summary>
    private static IEnumerable<string> Batches(string sql) =>
        System.Text.RegularExpressions.Regex.Split(sql, @"^\s*GO\s*$", System.Text.RegularExpressions.RegexOptions.Multiline | System.Text.RegularExpressions.RegexOptions.IgnoreCase)
            .Where(b => !string.IsNullOrWhiteSpace(b));
}
