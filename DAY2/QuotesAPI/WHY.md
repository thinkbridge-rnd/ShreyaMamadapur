# Why I moved quote validation into `Quote`

Before this refactor, the API checked the author and text when someone submitted a quote. But `Quote` itself had public setters, so code elsewhere in the app could create a quote and save it without going through those checks.

A CSV import is a good example. If we added one later, it could read a row, set the author and text, and save the quote directly. A row with 1,001 characters of text could get into the database even though the API would reject it. The importer would have to remember to do the same validation as the endpoint.

Now both the API and a future importer can call `Quote.Create(author, text)`. It trims both values and checks that the author is 1–200 characters and the text is 1–1,000 characters. If the CSV row is too long, the importer gets an error and can report the row before trying to save it.

I also made the text read-only after creation. When a quote is deleted, `Delete()` marks it as deleted. The database keeps the row, and regular queries leave it out. The rules for creating and deleting a quote now live in the class itself.