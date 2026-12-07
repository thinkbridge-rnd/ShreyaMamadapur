# AI reflection

I used Claude in the browser because my Free account could not finish signing
in to Claude Code. I gave it the working order code and asked for a plan before
it wrote anything. It was useful to see how STANDARD and EXPRESS could share
the base shipping calculation while keeping their own rules. A US standard
order at a net subtotal of 100 should ship free. An express order still pays
the base charge and the express surcharge. That was the first behavior I
wanted to check in the diff.

Claude's first patch used paths relative to the wrong folder. It pointed at
the original OrderController.cs in the repo root. I caught that with
`git apply --check` and asked for a patch that targeted Shop.Api instead.
The corrected patch applied, and all four existing tests passed.

Copilot saved me from writing the same test setup three times. It gave me
tests for a negative quantity, a quantity of 101, and an empty SKU. The empty
SKU test would miss a bug where an SKU made of spaces slips through, so I
changed the input to spaces. The helper also checks the status and response
type without checking the exact validation message. All seven tests passed.

At 2 AM IST, I would reach for Copilot first if I already knew which request
was failing. I could write down the bad input and get a small test running
before touching the shipping rules.