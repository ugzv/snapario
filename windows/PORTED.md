The Windows port matches the Mac app as of commit 90bcf7b.

From after it, these are ported too: scrolling capture and very tall pictures (67eb2cf, 601d2ec,
098bcbc, fa41625, 235448e), numbers on marks off unless asked for (36dc843), whole tops of news
pages (4684285), and scrolling by itself only when turned on (38d60c7, without slowing a hard
flick). Leave those parts out of the next catch-up.

To catch up later, port `git diff 90bcf7b HEAD -- Snapario SnaparioCore` the same way and update this commit id.
