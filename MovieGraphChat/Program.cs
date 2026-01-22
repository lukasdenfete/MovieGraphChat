using Neo4j.Driver;
using Microsoft.Extensions.Configuration;
using Microsoft.SemanticKernel;
using Microsoft.SemanticKernel.ChatCompletion;

var configBuilder = new ConfigurationBuilder()
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json");
IConfiguration config = configBuilder.Build();

var uri = config["Neo4jSettings:Uri"];
var user = config["Neo4jSettings:User"];
var password = config["Neo4jSettings:Password"];
var apiKey = config["AiSettings:ApiKey"];
var modelId = config["AiSettings:ModelId"];

if (string.IsNullOrEmpty(apiKey))
{
    Console.WriteLine("VARNING: Kunde inte läsa API-nyckeln från appsettings.json");
    return;
}

using var driver = GraphDatabase.Driver(uri, AuthTokens.Basic(user, password));

var builder = Kernel.CreateBuilder();
builder.AddOpenAIChatCompletion(modelId, apiKey);
var kernel = builder.Build();
var chatCompletionService = kernel.GetRequiredService<IChatCompletionService>();

//Instruktioner till LLM:en
var systemPrompt = @"
Du är en expert på Neo4j Cypher.

SCHEMA:
Nodes: (:Movie {title, released}), (:Person {name})
Relationships: (:Person)-[r:ACTED_IN {roles}]->(:Movie), (:Person)-[:DIRECTED]->(:Movie)

REGLER:
1. Svara ENBART med Cypher-koden.
2. Använd case-insensitive sökning.
3. VIKTIGT: Du ska ALLTID returnera 4 kolumner: Title, Year, Names, och Type.

LOGIK FÖR KOLUMNERNA 'Names' OCH 'Type':
   - Om användaren frågar efter REGISSÖRER (DIRECTED):
     Names: Returnera regissörens namn -> collect(p.name)
     Type: Returnera strängen 'Director' -> 'Director' as Type
   
   - Om användaren frågar efter SKÅDESPELARE (ACTED_IN):
     Names: Returnera rollnamnet -> collect(head(r.roles))
     Type: Returnera strängen 'Actor' -> 'Actor' as Type

EXEMPEL (Sök skådis):
MATCH (p:Person {name: 'Tom Hanks'})-[r:ACTED_IN]->(m:Movie)
RETURN m.title as Title, m.released as Year, collect(head(r.roles)) as Names, 'Actor' as Type

EXEMPEL (Sök regissör):
MATCH (p:Person)-[:DIRECTED]->(m:Movie) WHERE toLower(m.title) CONTAINS 'matrix'
RETURN m.title as Title, m.released as Year, collect(p.name) as Names, 'Director' as Type
";

var history = new ChatHistory(systemPrompt);

Console.WriteLine("--- Chatt med Neo4j (Skriv 'sluta' för att avsluta) ---");

while (true)
{
    Console.Write("\nFråga: ");
    var userInput = Console.ReadLine();
    if (string.IsNullOrWhiteSpace(userInput) || userInput.ToLower() == "sluta") break;

    history.AddUserMessage(userInput);

    try
    {
        //Hämta kod från AI
        var aiResponse = await chatCompletionService.GetChatMessageContentAsync(history);
        var cypherQuery = aiResponse.Content
            .Replace("```", "")
            .Trim();

        //Kör mot databasen
        await using var session = driver.AsyncSession();
        var result = await session.ExecuteReadAsync(async tx =>
        {
            var cursor = await tx.RunAsync(cypherQuery);
            return await cursor.ToListAsync();
        });

        Console.WriteLine("--- Svar ---");
        if (result.Count == 0)
        {
            Console.WriteLine("Hittade inget.");
        }
        else
        {
            foreach (var record in result)
            {
                //hämtar datan
                var title = record.Keys.Contains("Title") ? record["Title"].As<string>() : "Okänd film";
                var year = record.Keys.Contains("Year") ? record["Year"].ToString() : "????";
                
                // Hämta listan med namn
                var names = record.Keys.Contains("Names") ? record["Names"].As<List<string>>() : new List<string>();
                var namesString = string.Join(", ", names);
                
                //Hämta typ (director eller actor)
                var type = record.Keys.Contains("Type") ? record["Type"].As<string>() : "Unknown";
                string prefix;
                if (type == "Director")
                {
                    prefix = "Regisserades av";
                }
                else
                {
                    prefix = "Roll";
                }

                // Skriv ut meningen
                Console.WriteLine($"{title} ({year}) {prefix}: {namesString}");
            }
        }
        
        // Spara i historiken
        history.AddAssistantMessage(cypherQuery);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Något gick fel: {ex.Message}");
    }
}