#!/bin/sh
# Files of the job: repository/ and test.txt with the path of the test. The standard output is the JUnit report and nothing else.
set -eu
cp -R /input/repository /tmp/work
cd /tmp/work
exec node --test --test-reporter=junit "$(cat /input/test.txt)"
