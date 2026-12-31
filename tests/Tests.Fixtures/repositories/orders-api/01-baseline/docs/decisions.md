# Decisions

- The stock never goes below zero, also when two orders arrive at the same moment.
- An export of orders can take minutes and must stop when the client disconnects.
- The warm-up at the start reads at most ten rows and is not cancelable on purpose.
