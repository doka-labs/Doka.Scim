# scim2-tester through scim2-cli, installed from hash-pinned wheels.

FROM python:3.13.18-slim-trixie@sha256:8ecf205d1da0963036b80808e1d91b2a92c6eb305ecf9e663b5b4934e33d0f1f
COPY requirements.txt /opt/scim2-tester/requirements.txt
RUN pip install --no-cache-dir --disable-pip-version-check --require-hashes --only-binary :all: --no-deps \
    -r /opt/scim2-tester/requirements.txt
