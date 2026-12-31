# Decisions

- A customer sees only documents that belong to this customer. The gateway sets the name of the customer.
- The payment service repeats a message until it gets an answer. A repeated message must not change the balance again.
- A page has a fixed size, and the last one can be shorter. Every invoice is on some page.
- Files are served only from the directory they are configured for.
