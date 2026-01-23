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
    Console.WriteLine("WARNING: Could not read API key from appsettings.json");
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
     Names: Return name AND role -> collect(p.name + ' (' + head(r.roles) + ')')
     Type: Return the string 'Actor' -> 'Actor' as Type

EXAMPLE (Search for Actor):
MATCH (p:Person {name: 'Tom Hanks'})-[r:ACTED_IN]->(m:Movie)
RETURN m.title as Title, m.released as Year, collect(p.name + ' (' + head(r.roles) + ')') as Names, 'Actor' as Type

EXAMPLE (Search for Director):
MATCH (p:Person)-[:DIRECTED]->(m:Movie) WHERE toLower(m.title) CONTAINS 'matrix'
RETURN m.title as Title, m.released as Year, collect(p.name) as Names, 'Director' as Type
";


Console.WriteLine("--- Chat with Neo4j Movie Database (Type 'exit' to quit) ---");

while (true)
{
    Console.Write("\nQuestion: ");
    var userInput = Console.ReadLine();
    if (string.IsNullOrWhiteSpace(userInput) || userInput.ToLower() == "exit")
    {
        break;
    }
    
    //töm historiken lite för att inte förvirra nya logiken
    var history = new ChatHistory(systemPrompt);
    history.AddUserMessage(userInput);

    try
    {
        Console.Write("Thinking (Generating Cypher)... ");
        //Hämta kod från AI
        var aiResponse = await chatCompletionService.GetChatMessageContentAsync(history);
        var cypherQuery = aiResponse.Content
            .Replace("```", "")
            .Trim();
    
        Console.Write("Fetching data from Neo4j... ");
        //Kör mot databasen
        await using var session = driver.AsyncSession();
        var result = await session.ExecuteReadAsync(async tx =>
        {
            var cursor = await tx.RunAsync(cypherQuery);
            return await cursor.ToListAsync();
        });

        if (result.Count == 0)
        {
            Console.WriteLine("\nNo data found in the database matching your request.");
            continue;
        }
            //konvertera neo4j data till ett textblock för AI
            var contextData = new System.Text.StringBuilder();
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
                
                contextData.AppendLine($"- Movie: {title} ({year}) | Type: {type} | People/Roles: {namesString}");            }

        Console.WriteLine("Formulating answer...\n");
        
        //prompta AI:n för att svara  
        var ragPrompt = $@"
        The user asked: '{userInput}'
        Here is the raw data retrieved from the graph database:
        {contextData}
        INSTRUCTIONS:
        1. Answer the user's question naturally and strictly based on the data above.
        2. Do not invent information not present in the data.
        3. If listing movies or people, use bullet points for readability.
        4. Include the year of the movie and the specific role/job (Director/Actor) mentioned.
        5. REPLY IN THE SAME LANGUAGE AS THE USER'S QUESTION (Swedish or English).
        ";
            
        var finalAnswer = await chatCompletionService.GetChatMessageContentAsync(ragPrompt);
        Console.WriteLine("\n" + finalAnswer.Content);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"Something went wrong: {ex.Message}");
    }
}