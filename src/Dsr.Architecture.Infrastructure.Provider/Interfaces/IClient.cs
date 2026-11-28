using Dsr.Architecture.Result;

namespace Dsr.Architecture.Infrastructure.Provider.Interfaces;

public interface IClient
{
    Task<Outcome<TResponse>> Get<TResponse>(string path, Dictionary<string, string>? headers = null);
    Task<Outcome<TResponse>> Post<TResponse>(string path, string request, Dictionary<string, string>? headers = null);
    Task<Outcome<TResponse>> Post<TRequest, TResponse>(string path, TRequest request, Dictionary<string, string>? headers = null);
    Task<Outcome<TResponse>> Update<TResponse>(string path, string request, Dictionary<string, string>? headers = null);
    Task<Outcome<TResponse>> Update<TRequest, TResponse>(string path, TRequest request, Dictionary<string, string>? headers = null);
    Task<Outcome<TResponse>> Delete<TResponse>(string path, Dictionary<string, string>? headers = null);
}