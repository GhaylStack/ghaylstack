# Match the database distribution previously used by each entry point and its data volume.
ARG POSTGRES_IMAGE=postgres:18.7
FROM golang:1.26.11-alpine AS gosu
# The commit is gosu 1.20. Rebuild only this helper with the patched Go standard library.
WORKDIR /build
ENV CGO_ENABLED=0 GOTOOLCHAIN=local GOPROXY=https://proxy.golang.org
RUN go mod init ghaylstack.local/gosu-build && \
    go get github.com/tianon/gosu@29b939aa5bd4dc588af765b8248f6e39150d2565 golang.org/x/sys@v0.44.0 && \
    go build -trimpath -o /go/bin/gosu github.com/tianon/gosu

# Install the notices from the exact source modules used in the statically linked helper.
RUN set -eu; mkdir -p /notices; \
    cp /go/pkg/mod/github.com/tianon/gosu@*/LICENSE /notices/gosu-LICENSE; \
    cp /go/pkg/mod/github.com/moby/sys/user@*/LICENSE /notices/moby-user-LICENSE; \
    cp /go/pkg/mod/golang.org/x/sys@v0.44.0/LICENSE /notices/x-sys-LICENSE; \
    cp /usr/local/go/LICENSE /notices/go-LICENSE

FROM ${POSTGRES_IMAGE}
# Apply only fixes to affected installed packages, using this image's native signed repositories.
RUN set -eu; \
    if [ -f /etc/alpine-release ]; then \
        apk upgrade --no-cache busybox busybox-binsh libcrypto3 libssl3 libxml2 ssl_client; \
    else \
        apt-get update; \
        apt-get install -y --only-upgrade --no-install-recommends libzstd1 zstd login.defs passwd libxml2; \
        rm -rf /var/lib/apt/lists/*; \
    fi
COPY --from=gosu /go/bin/gosu /usr/local/bin/gosu
COPY --from=gosu /notices/ /usr/share/doc/ghaylstack-gosu/
RUN gosu --version && test "$(gosu postgres id -un)" = postgres
