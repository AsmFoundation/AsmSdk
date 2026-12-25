// gears - serves the page of the Gears example, with the two headers that threads need.
//
//   dotnet run --project samples/Gears/Web                                    http://localhost:5210
//   dotnet run --project samples/Gears/Web -- --urls http://localhost:8000    another address
//
// Threads and the graphics chip need a connection that the browser trusts: this computer's own (localhost), or
// HTTPS. A phone that opens http:// and this computer's address gets the first two gears and no more.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();       // "dotnet run" finds wwwroot and the modules where the build put them
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5210");

WebApplication app = builder.Build();
app.Use((context, next) =>
{
    IHeaderDictionary headers = context.Response.Headers;
    // With both of these the page gets a process without any other site's data in it, and so may share memory
    // between threads. The price is in the README: other sites' files need their permission from now on.
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    headers["Cross-Origin-Embedder-Policy"] = "require-corp";
    // Ask every time whether a file is still the same. Otherwise a browser may go on using the module of an
    // earlier build, for hours, and a change to the assembly seems to do nothing.
    headers.CacheControl = "no-cache";
    return next(context);
});
app.UseFileServer();
app.Run();
