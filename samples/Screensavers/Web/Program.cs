// screensavers - serves the page of the three screensavers, with the two headers that threads need.
//
//   dotnet run --project samples/Screensavers/Web                                    http://localhost:5220
//   dotnet run --project samples/Screensavers/Web -- --urls http://localhost:8000    another address
//
// #pixels, #horde or #war at the end of the address chooses the one that plays. Threads need a connection that the
// browser trusts: this computer's own (localhost), or HTTPS.
var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseStaticWebAssets();       // "dotnet run" finds wwwroot and the modules where the build put them
if (builder.Configuration["urls"] is null) builder.WebHost.UseUrls("http://localhost:5220");

WebApplication app = builder.Build();
app.Use((context, next) =>
{
    IHeaderDictionary headers = context.Response.Headers;
    // With both of these the page may share memory between threads. The Gears example (samples/Gears) says what they cost.
    headers["Cross-Origin-Opener-Policy"] = "same-origin";
    headers["Cross-Origin-Embedder-Policy"] = "require-corp";
    // Ask every time whether a file is still the same. Otherwise a browser may go on using the module of an earlier
    // build, and a change to the assembly seems to do nothing.
    headers.CacheControl = "no-cache";
    return next(context);
});
app.UseFileServer();
app.Run();
