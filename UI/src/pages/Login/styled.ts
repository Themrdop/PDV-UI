import styled from 'styled-components';

export const LoginWrapper = styled.main`
  align-items: center;
  background: #f9fafb;
  display: flex;
  justify-content: center;
  min-height: 100vh;
  padding: 1rem;
`;

export const LoginCard = styled.section`
  background: #fff;
  border: 1px solid #edf0f3;
  border-radius: 8px;
  box-shadow: 0 2px 8px rgba(0, 0, 0, 0.06);
  max-width: 380px;
  padding: 2rem;
  text-align: center;
  width: 100%;

  img {
    height: 64px;
    margin-bottom: 1rem;
  }

  h1 {
    font-size: 1.5rem;
    font-weight: 500;
    margin-bottom: 0.25rem;
  }

  p {
    color: #5f6368;
    margin-bottom: 1.5rem;
  }
`;