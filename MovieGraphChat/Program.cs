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
You are an expert in Neo4j Cypher.

SCHEMA:
Nodes: (:Movie {title, released}), (:Person {name})
Relationships: (:Person)-[r:ACTED_IN {roles}]->(:Movie), (:Person)-[:DIRECTED]->(:Movie)

RULES:
1. Answer ONLY with Cypher code. No markdown.
2. Use case-insensitive search (toLower).
3. IMPORTANT: You must ALWAYS return exactly 4 columns: Title, Year, Names, and Type.

LOGIC FOR 'Names' AND 'Type':
   - If the user asks for DIRECTORS (DIRECTED):
     Names: Return the director's name -> collect(p.name)
     Type: Return the string 'Director' -> 'Director' as Type
   
   - If the user asks for ACTORS (ACTED_IN):
     Names: Return the role name -> collect(head(r.roles))
     Type: Return the string 'Actor' -> 'Actor' as Type

EXAMPLE (Search for Actor):
MATCH (p:Person {name: 'Tom Hanks'})-[r:ACTED_IN]->(m:Movie)
RETURN m.title as Title, m.released as Year, collect(head(r.roles)) as Names, 'Actor' as Type

EXAMPLE (Search for Director):
MATCH (p:Person)-[:DIRECTED]->(m:Movie) WHERE toLower(m.title) CONTAINS 'matrix'
RETURN m.title as Title, m.released as Year, collect(p.name) as Names, 'Director' as Type
";

var history = new ChatHistory(systemPrompt);

Console.WriteLine("--- Chat with Neo4j Movie Database (Type 'exit' to quit) ---");

while (true)
{
    Console.Write("\nQuestion: ");
    var userInput = Console.ReadLine();
    if (string.IsNullOrWhiteSpace(userInput) || userInput.ToLower() == "quit") break;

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

        Console.WriteLine("--- Answer ---");
        if (result.Count == 0)
        {
            Console.WriteLine("No results found.");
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
                    prefix = "Directed by";
                }
                else
                {
                    prefix = "Role";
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