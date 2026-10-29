# AI usage policy

IskoCheck is a student project. The point of the project is that the four of us learn to build a web application, so the code in this repository is written by us, not generated for us.

AI tools may be part of the team as a tutor. They may not be part of the team as an author.

## What AI may do

- Explain a concept in plain words: what a SignalR hub is, what `TimeProvider` is for, why EF Core needs an index on a column.
- Explain an error message or a stack trace, and help you narrow down where the problem comes from.
- Review a pull request you wrote: point out a missing null check, a confusing name, a security problem.
- Suggest what to read next, or which part of the docs answers your question.
- Ask you questions that help you debug yourself, such as what you expected versus what you saw.
- Help with the English wording of documentation, comments and issue text.

## What AI must not do

- Write feature code, tests, migrations or views for you to paste in.
- Produce a file, a method or a Razor block that you commit without writing it yourself.
- Be the only thing you did to solve a task. If you cannot explain a line in your own words, it does not belong in the pull request.

This applies to every layer: C#, Razor, JavaScript, CSS, SQL, migrations and configuration. Generated code that slips through review will be reverted, and the task is redone by hand.

## How to ask well

Ask about the problem, not for the solution.

Good questions:

- "Explain why an antiforgery token stops a cross-site form POST from changing data."
- "My POST to /Status returns 403 and the log says nothing. What should I check first?"
- "What is the difference between a unique index and a filtered unique index, and why does the confirmation rule need one?"
- "Review my BoardController for privacy leaks: could any view model reach the rep's email?"

Bad questions:

- "Write the StatusController for me."
- "Give me the full Razor view for the posting form."
- "Generate the EF Core migration for the new entities."
- "Here is my error, rewrite the method."

If an answer contains code you did not write, treat it as an explanation of an approach. Close it, write your own version, and check that you can explain every line before committing.

## Disclosing AI use

Every pull request has an **AI use** field in the template. Say what you used AI for: concepts explained, errors debugged, wording checked, or code reviewed. Write "None" when you did not use it.

## Reviewers

Reviewers reject a pull request that contains pasted generated code, or that the author cannot explain. Ask the author to walk through the diff instead of arguing about style.

This policy exists so that the milestone reviews, the demo and the final defence are honest: the work you present is the work you can rebuild.
