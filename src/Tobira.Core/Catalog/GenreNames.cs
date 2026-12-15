namespace Tobira.Core.Catalog;

/// <summary>
/// Apple's genres endpoint only returns English or Japanese names, whatever the storefront or language asked for.
/// This table translates the category names by genre id so they follow the app language; Japanese keeps the
/// names Apple returns for the Japanese storefront, and ids missing here keep the name they came with.
/// </summary>
public static class GenreNames
{
    private static readonly Dictionary<int, (string En, string Es)> Table = new()
    {
        [1301] = ("Arts", "Arte"),
        [1302] = ("Personal Journals", "Diarios personales"),
        [1303] = ("Comedy", "Comedia"),
        [1304] = ("Education", "Educación"),
        [1305] = ("Kids & Family", "Niños y familia"),
        [1306] = ("Food", "Comida"),
        [1309] = ("TV & Film", "TV y cine"),
        [1310] = ("Music", "Música"),
        [1314] = ("Religion & Spirituality", "Religión y espiritualidad"),
        [1318] = ("Technology", "Tecnología"),
        [1320] = ("Places & Travel", "Lugares y viajes"),
        [1321] = ("Business", "Negocios"),
        [1324] = ("Society & Culture", "Sociedad y cultura"),
        [1402] = ("Design", "Diseño"),
        [1405] = ("Performing Arts", "Artes escénicas"),
        [1406] = ("Visual Arts", "Artes visuales"),
        [1410] = ("Careers", "Carreras profesionales"),
        [1412] = ("Investing", "Inversiones"),
        [1438] = ("Buddhism", "Budismo"),
        [1439] = ("Christianity", "Cristianismo"),
        [1440] = ("Islam", "Islam"),
        [1441] = ("Judaism", "Judaísmo"),
        [1443] = ("Philosophy", "Filosofía"),
        [1444] = ("Spirituality", "Espiritualidad"),
        [1459] = ("Fashion & Beauty", "Moda y belleza"),
        [1463] = ("Hinduism", "Hinduismo"),
        [1482] = ("Books", "Libros"),
        [1483] = ("Fiction", "Ficción"),
        [1484] = ("Drama", "Drama"),
        [1485] = ("Science Fiction", "Ciencia ficción"),
        [1486] = ("Comedy Fiction", "Ficción cómica"),
        [1487] = ("History", "Historia"),
        [1488] = ("True Crime", "Crimen real"),
        [1489] = ("News", "Noticias"),
        [1490] = ("Business News", "Noticias de negocios"),
        [1491] = ("Management", "Gestión"),
        [1492] = ("Marketing", "Marketing"),
        [1493] = ("Entrepreneurship", "Emprendimiento"),
        [1494] = ("Non-Profit", "Sin fines de lucro"),
        [1495] = ("Improv", "Improvisación"),
        [1496] = ("Comedy Interviews", "Entrevistas de comedia"),
        [1497] = ("Stand-Up", "Stand-up"),
        [1498] = ("Language Learning", "Aprendizaje de idiomas"),
        [1499] = ("How To", "Guías prácticas"),
        [1500] = ("Self-Improvement", "Superación personal"),
        [1501] = ("Courses", "Cursos"),
        [1502] = ("Leisure", "Ocio"),
        [1503] = ("Automotive", "Automoción"),
        [1504] = ("Aviation", "Aviación"),
        [1505] = ("Hobbies", "Pasatiempos"),
        [1506] = ("Crafts", "Manualidades"),
        [1507] = ("Games", "Juegos"),
        [1508] = ("Home & Garden", "Hogar y jardín"),
        [1509] = ("Video Games", "Videojuegos"),
        [1510] = ("Animation & Manga", "Animación y manga"),
        [1511] = ("Government", "Gobierno"),
        [1512] = ("Health & Fitness", "Salud y bienestar"),
        [1513] = ("Alternative Health", "Salud alternativa"),
        [1514] = ("Fitness", "Ejercicio"),
        [1515] = ("Nutrition", "Nutrición"),
        [1516] = ("Sexuality", "Sexualidad"),
        [1517] = ("Mental Health", "Salud mental"),
        [1518] = ("Medicine", "Medicina"),
        [1519] = ("Education for Kids", "Educación para niños"),
        [1520] = ("Stories for Kids", "Cuentos para niños"),
        [1521] = ("Parenting", "Crianza"),
        [1522] = ("Pets & Animals", "Mascotas y animales"),
        [1523] = ("Music Commentary", "Comentario musical"),
        [1524] = ("Music History", "Historia de la música"),
        [1525] = ("Music Interviews", "Entrevistas musicales"),
        [1526] = ("Daily News", "Noticias diarias"),
        [1527] = ("Politics", "Política"),
        [1528] = ("Tech News", "Noticias de tecnología"),
        [1529] = ("Sports News", "Noticias deportivas"),
        [1530] = ("News Commentary", "Comentario de actualidad"),
        [1531] = ("Entertainment News", "Noticias de entretenimiento"),
        [1532] = ("Religion", "Religión"),
        [1533] = ("Science", "Ciencia"),
        [1534] = ("Natural Sciences", "Ciencias naturales"),
        [1535] = ("Social Sciences", "Ciencias sociales"),
        [1536] = ("Mathematics", "Matemáticas"),
        [1537] = ("Nature", "Naturaleza"),
        [1538] = ("Astronomy", "Astronomía"),
        [1539] = ("Chemistry", "Química"),
        [1540] = ("Earth Sciences", "Ciencias de la Tierra"),
        [1541] = ("Life Sciences", "Ciencias de la vida"),
        [1542] = ("Physics", "Física"),
        [1543] = ("Documentary", "Documental"),
        [1544] = ("Relationships", "Relaciones"),
        [1545] = ("Sports", "Deportes"),
        [1546] = ("Soccer", "Fútbol"),
        [1547] = ("Football", "Fútbol americano"),
        [1548] = ("Basketball", "Baloncesto"),
        [1549] = ("Baseball", "Béisbol"),
        [1550] = ("Hockey", "Hockey"),
        [1551] = ("Running", "Running"),
        [1552] = ("Rugby", "Rugby"),
        [1553] = ("Golf", "Golf"),
        [1554] = ("Cricket", "Críquet"),
        [1555] = ("Wrestling", "Lucha"),
        [1556] = ("Tennis", "Tenis"),
        [1557] = ("Volleyball", "Voleibol"),
        [1558] = ("Swimming", "Natación"),
        [1559] = ("Wilderness", "Naturaleza salvaje"),
        [1560] = ("Fantasy Sports", "Fantasy sports"),
        [1561] = ("TV Reviews", "Reseñas de TV"),
        [1562] = ("After Shows", "Después del programa"),
        [1563] = ("Film Reviews", "Reseñas de cine"),
        [1564] = ("Film History", "Historia del cine"),
        [1565] = ("Film Interviews", "Entrevistas de cine"),
    };

    /// <summary>Name of one genre in the given app language ("es", "en", "ja"...); null when there is no translation.</summary>
    public static string? NameFor(int id, string? languageTag)
    {
        if (!Table.TryGetValue(id, out var names))
        {
            return null;
        }

        var language = (languageTag ?? string.Empty).Split('-', '_')[0].ToLowerInvariant();
        return language switch
        {
            "es" => names.Es,
            "en" => names.En,
            _ => null,
        };
    }

    /// <summary>Returns the genre tree with names in the app language. Japanese keeps Apple's own names.</summary>
    public static IReadOnlyList<PodcastGenre> Localize(IReadOnlyList<PodcastGenre> genres, string? languageTag) =>
        genres
            .Select(g => new PodcastGenre(
                g.Id,
                NameFor(g.Id, languageTag) ?? g.Name,
                Localize(g.Subgenres, languageTag)))
            .ToList();
}
