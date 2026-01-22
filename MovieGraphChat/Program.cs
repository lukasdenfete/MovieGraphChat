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
var systemPrompt = @"Du är en assistent som översätter frågor till Neo4j Cypher-kod.
Databasen innehåller filmer och personer.

SCHEMA:
Nodes: (:Movie {title, released, tagline}), (:Person {name, born})
Relationships: (:Person)-[:ACTED_IN {roles}]->(:Movie), (:Person)-[:DIRECTED]->(:Movie)

REGLER:
1. Svara ENBART med Cypher-koden. Inget annat prat.
2. Använd case-insensitive sökning (WHERE toLower(n.prop) CONTAINS...).
3. Sätt alltid en LIMIT 10 för att inte hämta för mycket.
";

//skapar chatthistorik med prompten
var history = new ChatHistory(systemPrompt);

Console.WriteLine("--- Chatt med Neo4j Movie Database, skriv 'sluta' för att avsluta");

while (true)
{
    Console.WriteLine("Fråga: ");
    var userInput = Console.ReadLine();
    if (userInput.ToLower() == "sluta")
    {
        break;
    }
    history.AddUserMessage(userInput);

    try
    {
        //Låt AI generera cypherkoden
        var aiResponse = await chatCompletionService.GetChatMessageContentAsync(history);
        var cypherQuery = aiResponse.Content;
        
        if (cypherQuery.Contains("```"))
        {
            cypherQuery = cypherQuery.Replace("```", "");
        }
        cypherQuery = cypherQuery.Trim();
        //Kör koden mot databasen
        await using var session = driver.AsyncSession();
        var result = await session.ExecuteReadAsync(async tx =>
        {
            var cursor = await tx.RunAsync(cypherQuery);
            return await cursor.ToListAsync();
        });

        //Skriv ut resultatet dynamiskt
        Console.WriteLine("--- Resultat ---");
        if (result.Count == 0)
        {
            Console.WriteLine("Inga träffar.");
        }
        else
        {
            foreach (var record in result)
            {
                //Skriv ut alla värden den hittar oavsett vad vi frågade efter
                foreach (var key in record.Keys)
                {
                    var value = record[key];
                    Console.WriteLine($"{key}: {value}");
                }
            }
        }
        //Lägg till svaret i historiken så den minns vad den gjort
        history.AddAssistantMessage(cypherQuery);
    }
    catch (Exception e)
    {
        Console.WriteLine($"Fel: " + e);
    }
}













/*
using var driver = GraphDatabase.Driver(uri, AuthTokens.Basic(user, password));
await using var session = driver.AsyncSession();
try
{
    //skickar cypherfråga 
    var searchFor = "Jack Nicholson";
    var cypherQuery =
        @"MATCH (actor:Person {name: $actorName})-[:ACTED_IN]->(movie:Movie)<-[:DIRECTED]-(director:Person)
                        RETURN movie.title as MovieTitle, director.name as DirectorName, movie.released as Year";
    var result = await session.ExecuteReadAsync(async tx =>
    {
        var cursor = await tx.RunAsync(cypherQuery, new { actorName = searchFor });
        return await cursor.ToListAsync();
    });

    //skriv ut resultatet 
    Console.WriteLine($"---Filmer med {searchFor} och vem som regisserat dem---");
    foreach (var record in result)
    {
        var movie = record["MovieTitle"].As<string>();
        var director = record["DirectorName"].As<string>();
        var year = record["Year"].As<int>();
        Console.WriteLine($"{movie}, {year} (Regisserad av: {director})");
    }
}
catch (Exception e)
{
    Console.WriteLine("Något gick fel:" + e.Message);
}
*/
