# MovieGraphChat 🎬

A Natural Language Interface for Neo4j using **C#**, **Microsoft Semantic Kernel**, and **Generative AI**.

This project is a Proof of Concept (PoC) demonstrating how to transform natural language questions into Cypher queries (GraphRAG), allowing users to query a graph database without writing a single line of code.

## Features
* **Text-to-Cypher Translation:** Converts natural language (Swedish/English) into executable Neo4j queries using OpenAI's GPT-4o.
* **GraphRAG Architecture:** Uses a schema-aware system prompt to guide the LLM in generating accurate graph traversals.
* **Secure Configuration:** Handles API keys and secrets securely via `appsettings.json` and strict `.gitignore` rules.
* **Containerized Database:** Runs Neo4j in a Docker container for a consistent development environment.

## Tech Stack
* **Language:** C# (.NET 9)
* **AI Integration:** Microsoft Semantic Kernel
* **Database:** Neo4j (running in Docker)
* **LLM:** OpenAI (gpt-4o-mini)
* **IDE:** JetBrains Rider / Visual Studio

## Prerequisites
Before running the project, ensure you have the following installed:
* [Docker Desktop](https://www.docker.com/products/docker-desktop/)
* [.NET 9 SDK](https://dotnet.microsoft.com/download)
* An [OpenAI API Key](https://platform.openai.com/)

## Installation & Setup

### 1. Clone the repository
git clone [https://github.com/lukasdenfete/MovieGraphChat.git](https://github.com/lukasdenfete/MovieGraphChat.git)
cd MovieGraphChat

### 2. Start the Database
Spin up the Neo4j instance using Docker Compose:
docker-compose up -d

Access the Neo4j Browser at: http://localhost:7474 Default credentials as defined in docker-compose.yml

### 3. Seed the Database
The application expects the standard "Movies" dataset.
* Open http://localhost:7474 in your browser.
* Login with the credentials above.
* Run the command :play movies in the query bar.
* Follow the guide and click the query block to CREATE the dataset.

### 4. Configure Secrets
Navigate to the project folder MovieGraphChat/.

Create a copy of the example configuration: cp appsettings.example.json appsettings.json

Open appsettings.json and paste your OpenAI API Key. (Note: appsettings.json is git-ignored to protect your secrets).

### Usage
Run the console application:

dotnet run --project MovieGraphChat

### Example Conversation:

Question: Who directed The Matrix? Answer: The Matrix (1999) was directed by Lana Wachowski, Lilly Wachowski.

Question: Which movies has Tom Hanks been in? Answer: Cloud Atlas, The Da Vinci Code, You've Got Mail...

### How it works
User Input: The app captures a question from the console.

Semantic Kernel: The input is sent to OpenAI along with a "System Prompt" that describes the Graph Schema (Nodes: Person, Movie; Relationships: ACTED_IN, DIRECTED).

Cypher Generation: The LLM translates the intent into a valid Cypher query (e.g., MATCH (p:Person)-[:DIRECTED]->(m:Movie)...).

Sanitization: The app cleans the generated code (removing Markdown tags).

Execution: The query is executed against the Neo4j container via Neo4j.Driver.

Response: The results are formatted and displayed to the user.

### Future Improvements
Add error handling for "hallucinated" node properties.

Implement a web-based chat UI.

Add support for follow-up questions (conversational memory).
