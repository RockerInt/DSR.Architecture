# DSR.Architecture.Infrastructure.Provider

![NuGet Version](https://img.shields.io/nuget/v/Dsr.Architecture.Infrastructure.Provider?style=flat-square)

This project provides a client for making RESTful API calls within the DSR.Architecture solution. It abstracts the complexities of HTTP communication, offering a simple and consistent way to interact with external services.

## Features

- **REST Client**: A simple client for making GET, POST, PUT, and DELETE requests.
- **Header Management**: Support for default and request-specific headers.
- **JSON Serialization**: Automatic serialization and deserialization of request and response bodies.

## Usage

Use this project to communicate with external RESTful APIs in a standardized way across the DSR.Architecture solution.

## Installation

Once published, install via NuGet:

```bash
dotnet add package DSR.Architecture.Infrastructure.Provider
```

## Dependencies

- DSR.Architecture.Domain (project reference)
- DSR.Architecture.Utilities (project reference)

## Contributing

Contributions are welcome! Please submit issues or pull requests via [GitHub](https://github.com/RockerInt/DSR.Architecture).

## License

This project is licensed under the MIT License. See the [LICENSE](https://github.com/RockerInt/DSR.Architecture/blob/main/LICENSE) for details.

## Authors

- Jonathan Jimenez

## Tags

infrastructure, provider, rest-client, http, api, architecture, modular, enterprise, dsr-architecture
