Write one file called OrderController.cs for an ASP.NET Core 10 minimal API using EF Core. Keep it around 300 lines, including the request types, entities, and DbContext. Assume the app registers the DbContext and maps the handler to POST /api/orders.

Make it look like old e-commerce code. Put everything in one big handler: request validation, customer and product lookups, stock checks, pricing, discounts, shipping, database saves, and building the HTTP response.

Make the method async and have it return Task<object>. Use synchronous EF queries and saves alongside at least one awaited EF call. Include exactly four empty catch { } blocks. Use anonymous response bodies and vary the error fields.

Include two small bugs: an off-by-one error in the loop that checks the order items, and a null reference when an optional field is missing. Keep the rest of the order rules easy to follow.

Return only the C# code. Leave out tests and comments explaining what’s wrong.