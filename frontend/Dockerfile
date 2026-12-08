# Next.js standalone image (ADR 0013 §4). Base images pinned by digest; build context is the repository root.
FROM node:26-bookworm-slim@sha256:c54438ba7af5c051f986abcbd084d07111a0c442343f3c27941806a4dddcb57c AS build
WORKDIR /repo
COPY package.json package-lock.json ./
COPY packages/design-tokens/package.json packages/design-tokens/
COPY packages/api-client/package.json packages/api-client/
COPY frontend/package.json frontend/
RUN npm ci --ignore-scripts
COPY contracts/ contracts/
COPY packages/ packages/
COPY frontend/ frontend/
ENV NEXT_TELEMETRY_DISABLED=1
RUN npm run build

# Runtime: distroless Node (no npm, no shell, no package manager), non-root. The build image's npm and Debian packages carried HIGH/CRITICAL
# findings that the runtime never needs (Trivy, first CI run 2026-12-05). The image's entrypoint is node.
FROM gcr.io/distroless/nodejs26-debian13:nonroot@sha256:077050cf9333a4f9e51239fa2d51edb4cb1d31047eb23bfc428a2b33218ddb98 AS runtime
ENV NODE_ENV=production NEXT_TELEMETRY_DISABLED=1 PORT=3000 HOSTNAME=0.0.0.0
WORKDIR /app
COPY --from=build --chown=nonroot:nonroot /repo/frontend/.next/standalone ./
COPY --from=build --chown=nonroot:nonroot /repo/frontend/.next/static ./frontend/.next/static
# `output: "standalone"` leaves public/ out; server.js (in ./frontend) serves it from ./frontend/public (help screenshots, D-55).
COPY --from=build --chown=nonroot:nonroot /repo/frontend/public ./frontend/public
# Entry point (slice 4.2): stamps every request with its TCP peer before Next.js sees it (scripts/peer-server.cjs, D-52, NFR-05).
COPY --from=build --chown=nonroot:nonroot /repo/frontend/scripts/peer-server.cjs ./frontend/peer-server.cjs
USER nonroot
EXPOSE 3000
HEALTHCHECK --interval=30s --timeout=3s CMD ["/nodejs/bin/node", "-e", "fetch('http://127.0.0.1:3000/api/health').then(r=>process.exit(r.ok?0:1)).catch(()=>process.exit(1))"]
CMD ["frontend/peer-server.cjs"]
