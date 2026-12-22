# scim2-tester through scim2-cli, installed from hash-pinned wheels.

FROM python:3.13.18-slim-trixie@sha256:608ead88b4be5e5f73e861b3fc7cc07076c9565a907051140a252e4d7be36534
COPY scim2-tester.requirements.txt /opt/scim2-tester/requirements.txt
RUN pip install --no-cache-dir --disable-pip-version-check --require-hashes --only-binary :all: --no-deps \
    -r /opt/scim2-tester/requirements.txt
